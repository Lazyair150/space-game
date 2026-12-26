using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Local host session coordinator. Owns the active preparation/battle session, the bound active
/// seat and the dispatch of host-bound commands. They-key state owners are delegated: fixture
/// composition to <see cref="HostFixtureFactory"/>, the hot-seat privacy projection to
/// <see cref="HostStateSnapshotter"/>, and the accepted-command transcript to
/// <see cref="HostTranscript"/>. All access is serialized by <see cref="_gate"/>.
/// </summary>
public sealed class LocalDuelService : IDisposable
{
    public const string FixtureModeEnvironmentVariable = "ATBDUEL_HOST_FIXTURE_MODE";
    public const string HotSeatModeEnvironmentVariable = "ATBDUEL_HOST_HOTSEAT";
    public const string TranscriptFormat = "atb-duel.host-transcript.v1";

    private const ulong DefaultSeed = 20261218UL;

    private readonly object _gate = new();
    private readonly HostContentRuntime _content;
    private readonly bool _fixtureMode;
    private readonly bool _hotSeat;
    private PlayerCharacterCollectionStore _characterCollection;
    private readonly HostTranscript _transcript = new();
    private AuthoritySession? _session;
    private PreparationSession? _preparation;
    private HostConceptSelection _concepts = HostConceptCatalog.Default;
    private ulong _seed = DefaultSeed;
    private int _intentCounter;
    private string? _aiNote;
    private string? _draftId;
    private PlayerSide _activeSeat = PlayerSide.Player0;

    public LocalDuelService(HostContentRuntime content, bool fixtureMode = false, bool hotSeat = false, ulong? initialSeed = null, bool suppressCollectionWrites = false)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _fixtureMode = fixtureMode;
        _hotSeat = hotSeat;
        _characterCollection = new PlayerCharacterCollectionStore(content.Document, persistent: !_fixtureMode, suppressWrites: suppressCollectionWrites);
        _seed = initialSeed ?? DefaultSeed;
        if (_fixtureMode)
        {
            _session = HostFixtureFactory.BuildSession(content, _seed, _hotSeat, NextFixtureIntentId);
            if (!_hotSeat)
            {
                DriveAi();
            }
        }
        else
        {
            _preparation = CreatePreparation();
            RestoreSkillInventories();
        }
    }

    /// <summary>
    /// Takes ownership of a verified replay session in place of the live one. Called only after
    /// the transcript's final kernel digest matched, so the previous live session is already
    /// known to be replaceable.
    /// </summary>
    private void AdoptSessionFrom(LocalDuelService replay)
    {
        ArgumentNullException.ThrowIfNull(replay);
        _session?.Dispose();
        replay._characterCollection.ResumePersistence();
        _session = replay._session;
        _preparation = replay._preparation;
        _concepts = replay._concepts;
        _characterCollection = replay._characterCollection;
        _seed = replay._seed;
        _activeSeat = replay._activeSeat;
        _intentCounter = replay._intentCounter;
        _draftId = null;
        _aiNote = null;
        replay._session = null;
        replay._preparation = null;
    }

    private long PreparationRevision
        => _preparation?.Revision
           ?? throw new InvalidOperationException("Preparation stage is not active.");

    public HostStateDto GetState()
    {
        lock (_gate)
        {
            return Snapshot();
        }
    }

    public HostStateDto GetSpectatorState()
    {
        lock (_gate)
        {
            if (_session is null)
            {
                throw new InvalidOperationException("A spectator battle view is available only after the battle has started.");
            }

            return HostStateSnapshotter.SnapshotSpectator(CurrentState());
        }
    }

    public HostStateDto Reset(ulong? seed)
    {
        lock (_gate)
        {
            var previousSession = _session;
            var nextSeed = seed ?? DefaultSeed;
            _intentCounter = 0;
            _seed = nextSeed;
            _concepts = HostConceptCatalog.Default;
            _aiNote = null;
            _draftId = null;
            _activeSeat = PlayerSide.Player0;
            _transcript.BeginReplay();
            if (_fixtureMode)
            {
                _session = HostFixtureFactory.BuildSession(_content, nextSeed, _hotSeat, NextFixtureIntentId);
                _preparation = null;
                if (!_hotSeat)
                {
                    DriveAi();
                }
            }
            else
            {
                _session = null;
                _preparation = CreatePreparation();
                RestoreSkillInventories();
            }

            _transcript.EndReplay();
            previousSession?.Dispose();
            return Snapshot();
        }
    }

    public HostStateDto CreateCharacter(HostCharacterCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Characters can only be added to the active player's collection during preparation.");

            var owner = ActivePreparationSeat();
            var created = _characterCollection.Create(owner, request.RoleId, request.Name);
            _preparation.RegisterCharacterProfile(owner, created.CharacterInstanceId, created.RoleId, created.Profile!);
            // Skill instances are granted to the seat, not minted per new character.
            return Snapshot();
        }
    }

    public HostStateDto UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Character profiles can only be edited during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            if (string.IsNullOrWhiteSpace(request.CharacterInstanceId)
                || !_characterCollection.TryGet(owner, request.CharacterInstanceId, out var character))
                throw new InvalidOperationException("The target character does not belong to the active player's collection.");
            if (_preparation.IsCharacterDeployed(owner, request.CharacterInstanceId))
                throw new InvalidOperationException("Remove the character from the active lineup before editing its intrinsic profile.");

            var previousProfile = character.Profile
                ?? throw new InvalidOperationException("The stored character profile is missing; the collection archive requires migration.");
            var updated = _characterCollection.UpdateProfile(owner, request.CharacterInstanceId, request.Profile
                ?? throw new ArgumentException("A character instance profile is required.", nameof(request)));
            _preparation.RegisterCharacterProfile(owner, updated.CharacterInstanceId, updated.RoleId, updated.Profile!);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordCharacterProfileUpdate(updated.CharacterInstanceId, previousProfile, updated.Profile!);
            return Snapshot();
        }
    }

    public HostStateDto CreateWeaponInstance(HostWeaponInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Weapons can only be created during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");

            var owner = ActivePreparationSeat();
            var instance = _characterCollection.CreateWeaponInstance(owner, request.DefinitionId);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordWeaponCreate(owner, instance);
            return Snapshot();
        }
    }


    public HostStateDto UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Weapon profiles can only be edited during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var id = new WeaponInstanceId(request.WeaponInstanceId);
            if (!_characterCollection.GetWeaponInventory(owner).TryGet(id, out var existing))
                throw new InvalidOperationException("The target weapon does not belong to the active player's inventory.");
            var previousProfile = existing.Profile;
            var updated = _characterCollection.UpdateWeaponProfile(owner, id, request.Profile
                ?? throw new ArgumentException("A weapon individual profile is required.", nameof(request)));
            _preparation.RegisterWeaponProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordWeaponProfileUpdate(owner, updated.Id.Value, previousProfile, updated.Profile);
            return Snapshot();
        }
    }

    public HostStateDto DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Weapons can only be removed during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");

            var owner = ActivePreparationSeat();
            var id = new WeaponInstanceId(request.WeaponInstanceId);
            if (!_characterCollection.GetWeaponInventory(owner).TryGet(id, out var instance))
                throw new InvalidOperationException("The selected weapon individual is not held by the active player's inventory.");
            _characterCollection.RemoveWeaponInstance(owner, id);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordWeaponDelete(owner, instance);
            return Snapshot();
        }
    }

    public HostStateDto CreateArmorInstance(HostArmorInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Armor can only be created during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var instance = _characterCollection.CreateArmorInstance(owner, request.DefinitionId);
            _preparation.RegisterArmorProfile(owner, instance.Id.Value, instance.Definition, instance.Profile);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordArmorCreate(owner, instance);
            return Snapshot();
        }
    }

    public HostStateDto UpdateArmorProfile(HostArmorProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Armor profiles can only be edited during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var id = new ArmorInstanceId(request.ArmorInstanceId);
            if (!_characterCollection.GetArmorInventory(owner).TryGet(id, out var existing))
                throw new InvalidOperationException("The target armor does not belong to the active player inventory.");
            var previous = existing.Profile;
            var updated = _characterCollection.UpdateArmorProfile(owner, id, request.Profile ?? throw new ArgumentException("Armor profile is required.", nameof(request)));
            _preparation.RegisterArmorProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordArmorProfileUpdate(owner, updated.Id.Value, previous, updated.Profile);
            return Snapshot();
        }
    }

    public HostStateDto DeleteArmorInstance(HostArmorInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Armor can only be removed during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var id = new ArmorInstanceId(request.ArmorInstanceId);
            if (!_characterCollection.GetArmorInventory(owner).TryGet(id, out var instance))
                throw new InvalidOperationException("The selected armor is not held by the active player.");
            _characterCollection.RemoveArmorInstance(owner, id);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordArmorDelete(owner, instance);
            return Snapshot();
        }
    }

    public HostStateDto CreateSkillInstance(HostSkillInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Skill scrolls can only be created during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var definition = _content.Document.Skills.FirstOrDefault(skill =>
                string.Equals(skill.Id, request.DefinitionId, StringComparison.Ordinal));
            if (definition is null)
                throw new ArgumentException($"Unknown skill definition '{request.DefinitionId}'.", nameof(request));

            var library = _characterCollection.GetSkillInventory(owner);
            var instance = SkillInventoryFactory.CreateAdditionalInstance(definition, library);
            var updated = library.Add(instance);
            _characterCollection.SaveSkillInventory(owner, updated);
            _preparation.RegisterSkillInventory(owner, updated);
            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordSkillCreate(owner, instance);
            return Snapshot();
        }
    }

    public HostStateDto DeleteSkillInstance(HostSkillInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                throw new InvalidOperationException("Skill scrolls can only be removed during preparation.");
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                throw new InvalidOperationException("Preparation revision is stale.");
            var owner = ActivePreparationSeat();
            var skillId = new SkillInstanceId(request.SkillInstanceId);
            var library = _characterCollection.GetSkillInventory(owner);
            if (!library.TryGet(skillId, out var instance)
                || !_preparation.ContainsSkillInstance(owner, request.SkillInstanceId))
                throw new InvalidOperationException("The selected skill scroll is not held by the active player's inventory and preparation state.");

            // Persist the inventory mutation first. The service lock and revision check make
            // the following Authority projection deterministic; storage failure leaves it intact.
            _characterCollection.RemoveSkillInstance(owner, skillId);
            var result = _preparation.RemoveSkillInstance(owner, revision, request.SkillInstanceId);
            if (!result.Accepted)
            {
                _characterCollection.SaveSkillInventory(owner, _characterCollection.GetSkillInventory(owner).Add(instance));
                throw new InvalidOperationException($"Skill scroll removal was rejected after persistence: {result.Reject}");
            }

            _transcript.RecordSkillDelete(owner, instance);
            return Snapshot();
        }
    }

    public HostStateDto TransferSkillInstance(HostSkillInstanceTransferRequest request)
        => throw new InvalidOperationException("Skill inventory is seat-owned. Install or uninstall the skill instance instead of transferring it between characters.");


    public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_preparation is null || _preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
                return new HostCharacterTransferResponse(false, "BattleStarted", Snapshot());
            if (request.Revision is not { } revision || revision != _preparation.Revision)
                return new HostCharacterTransferResponse(false, "StaleRevision", Snapshot());
            if (string.IsNullOrWhiteSpace(request.CharacterInstanceId))
                return new HostCharacterTransferResponse(false, "MalformedRequest", Snapshot());

            var source = ActivePreparationSeat();
            var target = source == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;

            var ownedBySource = _characterCollection.TryGet(source, request.CharacterInstanceId, out var sourceCharacter);
            var ownedByTarget = _characterCollection.TryGet(target, request.CharacterInstanceId, out var targetCharacter);
            if (!ownedBySource && !ownedByTarget)
                return new HostCharacterTransferResponse(false, "UnknownCharacter", Snapshot());
            var transferredCharacter = sourceCharacter ?? targetCharacter!;
            if (ownedBySource && _preparation.IsCharacterDeployed(source, request.CharacterInstanceId))
                return new HostCharacterTransferResponse(false, "CharacterDeployed", Snapshot());
            if (ownedByTarget && !ownedBySource)
            {
                // Idempotent replay: the persistent archive may already contain this transfer.
                if (!_preparation.IsCharacterDeployed(target, request.CharacterInstanceId))
                {
                    try
                    {
                        _preparation.RegisterCharacterProfile(target, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
                    }
                    catch (InvalidOperationException) { /* The receiving seat may already be locked. */ }
                }
                if (_transcript.Suppress)
                    _preparation.AdvanceRevisionForExternalMutation();
                return new HostCharacterTransferResponse(true, null, Snapshot());
            }

            if (!_preparation.UnregisterCharacterProfile(source, request.CharacterInstanceId))
                return new HostCharacterTransferResponse(false, "CharacterProfileMissing", Snapshot());

            try
            {
                _preparation.RegisterCharacterProfile(target, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
            }
            catch (InvalidOperationException)
            {
                _preparation.RegisterCharacterProfile(source, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
                return new HostCharacterTransferResponse(false, "TargetSeatLocked", Snapshot());
            }

            try
            {
                _characterCollection.TransferOwner(source, target, request.CharacterInstanceId);
            }
            catch
            {
                _preparation.UnregisterCharacterProfile(target, request.CharacterInstanceId);
                _preparation.RegisterCharacterProfile(source, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
                throw;
            }

            _preparation.AdvanceRevisionForExternalMutation();
            _transcript.RecordCharacterTransfer(source, target, request.CharacterInstanceId, sourceCharacter?.Loadout);
            return new HostCharacterTransferResponse(true, null, Snapshot());
        }
    }



    public HostIntentResponse Submit(HostIntentRequest request) => SubmitForSeat(_activeSeat, request);

    /// <summary>
    /// Submits an intent for a specific host-bound seat through the single authority intent path.
    /// The normal browser entry always passes <see cref="_activeSeat"/>; transcript replay and
    /// the deterministic AI driver use this overload with their recorded/driven seat.
    /// </summary>
    private HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (_hotSeat && seat != _activeSeat)
            {
                throw new InvalidOperationException(
                    $"Hot-seat authority is assigned to {_activeSeat}, not {seat}.");
            }

            var session = RequireBattleSession();
            var envelope = new IntentEnvelope
            {
                IntentId = $"host-{SeatTag(seat)}-{++_intentCounter}",
                ApiVersion = AtbDuelApi.Version,
                Kind = request.Kind,
                ExpectedRevision = session.Revision,
                PlayerSlot = seat,
                Plan = request.Plan,
                UnitId = request.UnitId,
                NewTarget = request.NewTarget,
            };
            var ack = session.SubmitIntent(seat, envelope);
            if (ack.Accepted)
            {
                _transcript.RecordIntent(seat, request.Kind, request.Plan, request.UnitId, request.NewTarget);
                _draftId = null;
                if (!_hotSeat && !_transcript.Suppress)
                {
                    DriveAi();
                }
            }

            return new HostIntentResponse(ack, Snapshot());
        }
    }

    /// <summary>
    /// Export the complete owner-visible replay (initial view + projected events + current view).
    /// Uses the same Authority projector as live state, so opponent private worlds never enter it.
    /// The returned document is data only; Host has no import/restore operation.
    /// </summary>
    public HostReplayExportDto ExportReadOnlyReplay()
    {
        lock (_gate)
        {
            var session = RequireBattleSession();
            var viewer = HostStateSnapshotter.ResolveReplayViewer(CurrentState());
            var phaseGraph = _concepts.PhaseGraph;
            var protocol = _concepts.Protocol;
            var phaseTrace = new List<string> { phaseGraph.InitialPhaseId };
            var beginTransition = phaseGraph.Transitions.FirstOrDefault(edge => edge.FromPhaseId == phaseGraph.InitialPhaseId && edge.Trigger == PhaseTrigger.BeginBattle);
            if (beginTransition is not null) phaseTrace.Add(beginTransition.ToPhaseId);
            var finalPhase = session.GetView(viewer).Battle.Phase;
            if (!string.Equals(phaseTrace[^1], finalPhase, StringComparison.Ordinal)) phaseTrace.Add(finalPhase);
            var lockOperations = _transcript.Operations.Where(operation => operation.Op == "prep.lock").ToArray();
            var preparationTrace = new List<string>();
            if (lockOperations.Length > 0)
            {
                preparationTrace.Add(protocol.Initial.ToString());
                var preparationNode = protocol.Initial;
                foreach (var _ in lockOperations)
                {
                    var trigger = preparationNode == PreparationNode.PreparingPlayer0
                        ? PreparationTrigger.LockPlayer0
                        : PreparationTrigger.LockPlayer1;
                    if (protocol.TryNext(preparationNode, trigger, out var nextNode))
                    {
                        preparationNode = nextNode;
                        preparationTrace.Add(preparationNode.ToString());
                    }
                }
                if (protocol.TryNext(preparationNode, PreparationTrigger.Compile, out var consumedNode))
                    preparationTrace.Add(consumedNode.ToString());
            }
            var context = new HostReplayContextDto(
                HostConceptCatalog.StateOf(_concepts),
                session.ExportReplayConfigurationDigest(),
                phaseTrace,
                preparationTrace,
                HostConceptCatalog.Descriptors,
                phaseGraph.Id,
                phaseGraph.Phases.Select(node => new HostReplayPhaseNodeDto(
                    node.Id,
                    node.Name,
                    Enum.GetValues<PhaseCapability>()
                        .Where(capability => capability != PhaseCapability.None && node.Capabilities.HasFlag(capability))
                        .Select(capability => capability.ToString())
                        .ToArray())).ToArray(),
                phaseGraph.Transitions.Select(edge => new HostReplayPhaseTransitionDto(
                    edge.FromPhaseId, edge.ToPhaseId, edge.Trigger.ToString())).ToArray(),
                protocol.Id,
                protocol.Nodes.Select(node => new HostReplayProtocolNodeDto(
                    node.Id.ToString(),
                    node.Capabilities.Select(capability => capability.ToString()).ToArray())).ToArray(),
                protocol.Transitions.Select(edge => new HostReplayProtocolTransitionDto(
                    edge.From.ToString(), edge.To.ToString(), edge.Trigger.ToString())).ToArray());
            return new HostReplayExportDto(
                "atb-duel.readonly-replay.v1",
                true,
                AtbDuelApi.Version,
                _content.Document.ContentVersion,
                session.ExportProjectedReplay(viewer),
                context);
        }
    }

    /// <summary>
    /// Exposes the Authority's owner-private draft methods to the local page. ADR-0006 keeps
    /// Host independent of Transport, so this adapter binds the active seat itself and maps the
    /// Authority's structured rejections; it never evaluates actions or mutates rule state.
    /// </summary>
    public HostDraftResponse ApplyDraft(HostDraftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var session = RequireBattleSession();
            if (request.Operation is not { } operation)
            {
                throw new ArgumentException("A draft operation is required.", nameof(request));
            }

            var draftId = request.DraftId ?? _draftId;
            if (operation != HostDraftOperation.Open && string.IsNullOrWhiteSpace(draftId))
            {
                return Reject(operation, HostDraftRejectCode.MalformedRequest);
            }

            switch (operation)
            {
                case HostDraftOperation.Open:
                    return MapDraftResult(operation, session.OpenActionDraft(_activeSeat));

                case HostDraftOperation.AppendStep:
                    return MapDraftResult(
                        operation,
                        session.TryAppendActionDraftStep(_activeSeat, draftId!, request.Step!));

                case HostDraftOperation.Rollback:
                    if (request.Depth is not { } depth)
                    {
                        return Reject(operation, HostDraftRejectCode.MalformedRequest);
                    }

                    return MapDraftResult(
                        operation,
                        session.RollbackActionDraft(_activeSeat, draftId!, depth));

                case HostDraftOperation.Cancel:
                    var cancelled = session.CancelActionDraft(_activeSeat, draftId!);
                    if (cancelled.Accepted)
                    {
                        _draftId = null;
                    }

                    return MapDraftResult(operation, cancelled);

                case HostDraftOperation.View:
                    var view = session.GetActionDraftView(_activeSeat, draftId!);
                    if (view is null)
                    {
                        return Reject(operation, HostDraftRejectCode.DraftNotOpen);
                    }

                    _draftId = view.DraftId;
                    return new HostDraftResponse(operation, true, null, null, null, Snapshot());

                case HostDraftOperation.Confirm:
                    return ConfirmDraft(operation, draftId!);

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown draft operation.");
            }
        }
    }

    private PreparationSession CreatePreparation()
        => PreparationSession.Create(
            _content.Document,
            _seed,
            _concepts.Battlefield,
            _concepts.Protocol,
            _concepts.PhaseGraph,
            _concepts.Tempo,
            _concepts.Visibility,
            _concepts.RuleSet);

    /// <summary>
    /// Replaces one or more environment/rule concepts before battle starts. Absent slots keep
    /// their current concept. The preparation session is rebuilt from the new concepts and the
    /// accepted preparation commands are replayed; if they no longer fit (for example a 3-seat
    /// roster on a 1v1 arena) the request is rejected and the live session is untouched.
    /// </summary>
    public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (request.Revision is not { } revision)
                throw new ArgumentException("A preparation revision is required.", nameof(request));
            if (_preparation is null)
                return new HostConceptResponse(false, "BattleStarted", Snapshot());
            if (revision != _preparation.Revision)
                return new HostConceptResponse(false, "StaleRevision", Snapshot());

            var selected = HostConceptCatalog.Resolve(request, _concepts, out var unknownSlot, out var unknownId);
            if (selected is null)
                throw new ArgumentException($"Unknown concept '{unknownId}' for slot '{unknownSlot}'.");

            try
            {
                var rebuilt = RebuildPreparation(selected, _transcript.Operations);
                _preparation = rebuilt;
                _concepts = selected;
                _transcript.RecordConcepts(HostConceptCatalog.StateOf(selected).Ids);
                return new HostConceptResponse(true, null, Snapshot());
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                return new HostConceptResponse(false, "IncompatibleWithPreparation", Snapshot());
            }
        }
    }

    private PreparationSession RebuildPreparation(
        HostConceptSelection selection,
        IReadOnlyList<HostTranscriptOperation> operations)
    {
        var previous = _concepts;
        _concepts = selection;
        try
        {
            // Rebuild against a detached collection rewound to the beginning of the command
            // transcript. The live collection remains at its final state if replay is rejected.
            var candidateCollection = _characterCollection.CreateIsolatedCopy(_content.Document);
            RewindCollectionToTranscriptStart(candidateCollection, operations);
            var candidate = CreatePreparation();
            RestoreSkillInventories(candidate, candidateCollection);
            foreach (var operation in operations)
            {
                var seat = StageSeat(candidate.Stage);
                switch (operation.Op)
                {
                    case "concept.select":
                        break;
                    case "collection.transfer":
                        ReplayCharacterTransfer(
                            candidate,
                            candidateCollection,
                            operation.FromSeat ?? throw new InvalidOperationException("Character transfer is missing its source seat."),
                            operation.ToSeat ?? throw new InvalidOperationException("Character transfer is missing its target seat."),
                            operation.CharacterInstanceId ?? throw new InvalidOperationException("Character transfer is missing its individual id."));
                        break;
                    case "collection.profile.update":
                        ReplayCharacterProfileUpdate(candidate, candidateCollection, operation);
                        break;
                    case "collection.weapon.profile.update":
                        ReplayWeaponProfileUpdate(candidate, candidateCollection, operation);
                        break;
                    case "collection.armor.create":
                    case "collection.armor.delete":
                    case "collection.armor.profile.update":
                        ReplayArmorOperation(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.create":
                        ReplayCreateSkillInstance(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.delete":
                        ReplayDeleteSkillInstance(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.transfer":
                        ReplaySkillInstanceTransfer(candidate, candidateCollection, operation);
                        break;
                    case "prep.setSlot":
                        RequireReplay(candidate.SetSlot(seat, candidate.Revision, operation.SlotIndex!.Value, operation.Selection!).Accepted);
                        break;
                    case "prep.clearSlot":
                        RequireReplay(candidate.ClearSlot(seat, candidate.Revision, operation.SlotIndex!.Value).Accepted);
                        break;
                    case "prep.setPosition":
                        RequireReplay(candidate.SetPosition(seat, candidate.Revision, operation.SlotIndex!.Value, operation.Cell!.Value).Accepted);
                        break;
                    case "prep.configureSkillOrders":
                        RequireReplay(candidate.ConfigureSkillOrders(seat, candidate.Revision, operation.SkillInstanceId!, operation.SkillOrders!).Accepted);
                        break;
                    case "prep.lock":
                        RequireReplay(candidate.Lock(seat, candidate.Revision).Accepted);
                        break;
                }
            }
            return candidate;
        }
        finally
        {
            _concepts = previous;
        }
    }


    private static void ReplayWeaponProfileUpdate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var weaponId = new WeaponInstanceId(operation.WeaponInstanceId
            ?? throw new InvalidOperationException("Transcript weapon profile update is missing its weapon id."));
        var profile = operation.WeaponProfile
            ?? throw new InvalidOperationException("Transcript weapon profile update is missing its profile.");
        var owner = operation.Seat ?? StageSeat(preparation.Stage);
        var updated = collection.UpdateWeaponProfile(owner, weaponId, profile);
        preparation.RegisterWeaponProfile(owner, weaponId.Value, updated.Definition, updated.Profile);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayArmorOperation(PreparationSession preparation, PlayerCharacterCollectionStore collection, HostTranscriptOperation operation)
    {
        var owner = operation.Seat ?? StageSeat(preparation.Stage);
        var rawId = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor operation is missing its instance id.");
        var id = new ArmorInstanceId(rawId);
        switch (operation.Op)
        {
            case "collection.armor.create":
            {
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor creation is missing its definition id.");
                if (!collection.GetArmorInventory(owner).TryGet(id, out var existing))
                {
                    var created = collection.CreateArmorInstance(owner, definitionId, rawId);
                    preparation.RegisterArmorProfile(owner, created.Id.Value, created.Definition, created.Profile);
                }
                else if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal)) throw new InvalidOperationException("Transcript armor creation conflicts with an existing instance.");
                break;
            }
            case "collection.armor.delete": collection.RemoveArmorInstance(owner, id); break;
            case "collection.armor.profile.update":
            {
                var profile = operation.ArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its profile.");
                var updated = collection.UpdateArmorProfile(owner, id, profile);
                preparation.RegisterArmorProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
                break;
            }
        }
        preparation.AdvanceRevisionForExternalMutation();
    }
    private static void ReplayCharacterProfileUpdate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var characterId = operation.CharacterInstanceId
            ?? throw new InvalidOperationException("Transcript character profile update is missing its character id.");
        var profile = operation.CharacterProfile
            ?? throw new InvalidOperationException("Transcript character profile update is missing its profile.");
        var owner = StageSeat(preparation.Stage);
        var updated = collection.UpdateProfile(owner, characterId, profile);
        preparation.RegisterCharacterProfile(owner, characterId, updated.RoleId, updated.Profile!);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayCharacterTransfer(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        PlayerSide from,
        PlayerSide to,
        string characterInstanceId)
    {
        if (from == to)
            throw new InvalidOperationException("A character transfer must target the other seat.");
        if (from != StageSeat(preparation.Stage))
            throw new InvalidOperationException("Character transfer source does not match the preparation stage.");
        if (!collection.TryGet(from, characterInstanceId, out var transferredCharacter))
            throw new InvalidOperationException($"Transferred character '{characterInstanceId}' is not in the recorded source seat.");
        if (preparation.IsCharacterDeployed(from, characterInstanceId))
            throw new InvalidOperationException($"Deployed character '{characterInstanceId}' cannot be transferred.");
        if (!preparation.UnregisterCharacterProfile(from, characterInstanceId))
            throw new InvalidOperationException($"Transferred character '{characterInstanceId}' has no source-seat profile.");
        try
        {
            preparation.RegisterCharacterProfile(to, characterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
        }
        catch
        {
            preparation.RegisterCharacterProfile(from, characterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
            throw;
        }

        collection.TransferOwner(from, to, characterInstanceId);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static PlayerSide StageSeat(PreparationStage stage) => stage switch
    {
        PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
        PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
        _ => PlayerSide.Player0,
    };

    private static void RequireReplay(bool accepted)
    {
        if (!accepted)
            throw new InvalidOperationException("Accepted preparation commands cannot be replayed under the new concepts.");
    }

    /// <summary>
    /// Applies one Host-bound preparation command to the Authority preparation session. The
    /// acting seat is always taken from the Authority's stage; no browser-supplied identity enters.
    /// </summary>
    public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (request.Operation is not { } operation)
            {
                throw new ArgumentException("A preparation operation is required.", nameof(request));
            }

            var revision = request.Revision
                ?? throw new ArgumentException("A preparation revision is required.", nameof(request));
            if (_preparation is null)
            {
                return new HostPreparationResponse(operation, false, PreparationRejectCode.AlreadyConsumed, null, Snapshot());
            }

            if (operation == HostPreparationOperation.BeginBattle)
            {
                if (revision != _preparation.Revision)
                {
                    return PreparationReject(operation, PreparationRejectCode.StaleRevision);
                }

                var compiled = _preparation.Compile();
                if (!compiled.Accepted || compiled.Session is null)
                {
                    return PreparationReject(operation, compiled.Reject);
                }

                _session = compiled.Session;
                _activeSeat = PlayerSide.Player0;
                // Preparation is deliberately controller-agnostic (both seats are external humans).
                // The default local PvE host binds Player1 to the deterministic baseline AI; the
                // opt-in hot-seat mode keeps Player1 as a second external human seat.
                if (!_hotSeat)
                {
                    _session.RebindController(PlayerSide.Player1, new BaselineAiController("pve-ai-p1"));
                }

                _preparation = null;
                _draftId = null;
                _aiNote = null;
                var ack = Submit(new HostIntentRequest { Kind = IntentKind.BeginBattle }).Ack;
                return new HostPreparationResponse(operation, ack.Accepted, PreparationRejectCode.None, ack, Snapshot());
            }

            var seat = _preparation.Stage switch
            {
                PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
                PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
                _ => PlayerSide.Player0,
            };
            PreparationCommandResult result;
            switch (operation)
            {
                case HostPreparationOperation.SetSlot:
                    if (request.SlotIndex is not { } setSlot || request.Selection is null)
                    {
                        throw new ArgumentException("SetSlot requires a slot index and selection.", nameof(request));
                    }

                    if (revision != _preparation.Revision)
                        return PreparationReject(operation, PreparationRejectCode.StaleRevision);

                    var selection = request.Selection;
                    PlayerOwnedCharacterProfile ownedCharacter;
                    if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId))
                    {
                        // Older local clients are migrated by creating an owned individual once;
                        // subsequent edits and matches carry the resulting stable identity.
                        ownedCharacter = _characterCollection.Create(seat, selection.RoleId, null);
                        selection = selection with { CharacterInstanceId = ownedCharacter.CharacterInstanceId };
                        _preparation.RegisterCharacterProfile(seat, ownedCharacter.CharacterInstanceId, ownedCharacter.RoleId, ownedCharacter.Profile!);
                    }
                    else if (!_characterCollection.TryGet(seat, selection.CharacterInstanceId, out ownedCharacter))
                    {
                        return PreparationReject(operation, PreparationRejectCode.UnknownCharacter);
                    }

                    if (!string.Equals(ownedCharacter.RoleId, selection.RoleId, StringComparison.Ordinal))
                        return PreparationReject(operation, PreparationRejectCode.CharacterRoleMismatch);

                    selection = _characterCollection.PrepareLoadout(seat, selection);
                    foreach (var armorInstanceId in selection.ArmorInstanceIds ?? [])
                    {
                        if (!_characterCollection.GetArmorInventory(seat).TryGet(new ArmorInstanceId(armorInstanceId), out var armor))
                            return PreparationReject(operation, PreparationRejectCode.UnknownArmor);
                        _preparation.RegisterArmorProfile(seat, armor.Id.Value, armor.Definition, armor.Profile);
                    }

                    result = _preparation.SetSlot(seat, revision, setSlot, selection);
                    if (result.Accepted)
                    {
                        _characterCollection.SaveSkillInventory(
                            seat,
                            _preparation.GetSkillInventory(seat));
                        _characterCollection.SaveLoadout(seat, _preparation.GetSelection(seat, setSlot));
                    }
                    break;

                case HostPreparationOperation.ClearSlot:
                    if (request.SlotIndex is not { } clearSlot)
                    {
                        throw new ArgumentException("ClearSlot requires a slot index.", nameof(request));
                    }

                    string? clearedCharacterId = null;
                    try
                    {
                        clearedCharacterId = _preparation.GetSelection(seat, clearSlot).CharacterInstanceId;
                    }
                    catch (InvalidOperationException)
                    {
                        clearedCharacterId = null;
                    }

                    result = _preparation.ClearSlot(seat, revision, clearSlot);
                    if (result.Accepted && !string.IsNullOrWhiteSpace(clearedCharacterId))
                    {
                        _characterCollection.ClearLoadout(seat, clearedCharacterId);
                    }
                    break;
                case HostPreparationOperation.SetPosition:
                    if (request.SlotIndex is not { } positionSlot || request.Cell is not { } cell)
                    {
                        throw new ArgumentException("SetPosition requires a slot index and battlefield cell.", nameof(request));
                    }

                    result = _preparation.SetPosition(seat, revision, positionSlot, cell);
                    break;

                case HostPreparationOperation.ConfigureSkillOrders:
                    if (string.IsNullOrWhiteSpace(request.SkillInstanceId) || request.SkillOrders is null)
                    {
                        throw new ArgumentException("ConfigureSkillOrders requires a skill instance id and order list.", nameof(request));
                    }

                    result = _preparation.ConfigureSkillOrders(seat, revision, request.SkillInstanceId, request.SkillOrders);
                    if (result.Accepted)
                        _characterCollection.SaveSkillInventory(seat, _preparation.GetSkillInventory(seat));
                    break;

                case HostPreparationOperation.Lock:
                    result = _preparation.Lock(seat, revision);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown preparation operation.");
            }

            if (result.Accepted)
            {
                var normalizedSelection = operation == HostPreparationOperation.SetSlot && request.SlotIndex is { } recordedSlot
                    ? _preparation?.GetSelection(seat, recordedSlot)
                    : null;
                _transcript.RecordPrep(operation, request, normalizedSelection);
            }

            return new HostPreparationResponse(operation, result.Accepted, result.Reject, null, Snapshot());
        }
    }

    /// <summary>Export the accepted-command transcript for the current started battle.</summary>
    public HostTranscriptDto ExportTranscript()
    {
        lock (_gate)
        {
            if (_fixtureMode)
            {
                throw new InvalidOperationException("Transcript export is not available in fixture mode.");
            }

            var session = RequireBattleSession();
            var meta = _content.ToMeta();
            return _transcript.Export(
                TranscriptFormat,
                AtbDuelApi.Version,
                meta.ContentVersion,
                _content.ContentHash,
                _seed,
                _hotSeat,
                session.ExportReplayDigest());
        }
    }

    /// <summary>
    /// Rebuild the battle from an accepted-command transcript. Format, API, content and mode
    /// checks happen before any live state is touched; replay then runs through the public
    /// host command surface and the kernel digest must match the recording.
    /// </summary>
    public HostStateDto ImportTranscript(HostTranscriptDto transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        lock (_gate)
        {
            if (_fixtureMode)
            {
                throw new InvalidOperationException("Transcript import is not available in fixture mode.");
            }

            if (!string.Equals(transcript.Format, TranscriptFormat, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unsupported transcript format '{transcript.Format}'.");
            }

            if (!string.Equals(transcript.ApiVersion, AtbDuelApi.Version, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Transcript API version '{transcript.ApiVersion}' does not match host '{AtbDuelApi.Version}'.");
            }

            var meta = _content.ToMeta();
            if (!string.Equals(transcript.ContentVersion, meta.ContentVersion, StringComparison.Ordinal)
                || !string.Equals(transcript.ContentHash, _content.ContentHash, StringComparison.Ordinal))
            {
                throw new ArgumentException("Transcript content version/hash does not match this host.");
            }

            if (transcript.HotSeat != _hotSeat)
            {
                throw new ArgumentException(
                    $"Transcript was recorded with hotSeat={transcript.HotSeat}, but this host is hotSeat={_hotSeat}.");
            }

            if (transcript.Operations is null)
            {
                throw new ArgumentException("Transcript operations are required.");
            }

            using var replay = new LocalDuelService(
                _content,
                fixtureMode: false,
                hotSeat: transcript.HotSeat,
                initialSeed: transcript.Seed,
                suppressCollectionWrites: true);
            replay._transcript.BeginReplay();
            replay.RestoreStartingCollectionState(transcript.Operations);
            try
            {
                for (var index = 0; index < transcript.Operations.Count; index++)
                {
                    var operation = transcript.Operations[index]
                        ?? throw new ArgumentException($"Transcript operation {index} is null.");
                    ReplayTranscriptOperation(replay, operation, index);
                }

                var digest = replay._session?.ExportReplayDigest()
                    ?? throw new InvalidOperationException("Transcript did not reach a battle session.");
                if (!string.Equals(digest, transcript.Digest, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Transcript digest mismatch: reconstructed battle differs from the recording.");
                }

                AdoptSessionFrom(replay);
                _transcript.ReplaceOperations(transcript.Operations);
                return Snapshot();
            }
            finally
            {
                replay._transcript.EndReplay();
            }
        }
    }

    /// <summary>
    /// Rewinds the detached replay collection to the state before its recorded character and
    /// skill-inventory mutations. The live collection is never modified during preflight.
    /// </summary>
    private void RestoreStartingCollectionState(IReadOnlyList<HostTranscriptOperation> operations)
    {
        RewindCollectionToTranscriptStart(_characterCollection, operations);
        _preparation = CreatePreparation();
        RestoreSkillInventories();
    }

    private static void RewindCollectionToTranscriptStart(
        PlayerCharacterCollectionStore collection,
        IReadOnlyList<HostTranscriptOperation> operations)
    {
        foreach (var operation in operations.Reverse())
        {
            if (operation.Op == "collection.transfer")
            {
                var from = operation.FromSeat
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its source seat.");
                var to = operation.ToSeat
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its target seat.");
                var characterId = operation.CharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its individual id.");
                if (from == to)
                    throw new InvalidOperationException("Transcript character transfer must change seats.");

                if (collection.TryGet(to, characterId, out _))
                {
                    collection.TransferOwner(to, from, characterId);
                    if (operation.Selection is { } previousComposition)
                        collection.SaveLoadout(from, previousComposition);
                }
                else if (!collection.TryGet(from, characterId, out _))
                    throw new InvalidOperationException($"Transcript character '{characterId}' is not owned by either transfer seat.");
            }
            else if (operation.Op == "collection.weapon.delete")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its instance id.");
                var definitionId = operation.WeaponDefinitionId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its definition id.");
                var library = collection.GetWeaponInventory(owner);
                if (!library.TryGet(new WeaponInstanceId(instanceId), out var existing))
                    collection.CreateWeaponInstance(owner, definitionId, instanceId, operation.WeaponSkillSlotInstanceIds);
                else if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Transcript weapon '{instanceId}' has a conflicting definition while rewinding.");
            }
            else if (operation.Op == "collection.profile.update")
            {
                var characterId = operation.CharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript character profile update is missing its character id.");
                var previousProfile = operation.PreviousCharacterProfile
                    ?? throw new InvalidOperationException("Transcript character profile update is missing its previous profile.");
                var owner = collection.TryGet(PlayerSide.Player0, characterId, out _)
                    ? PlayerSide.Player0
                    : collection.TryGet(PlayerSide.Player1, characterId, out _)
                        ? PlayerSide.Player1
                        : throw new InvalidOperationException($"Transcript character '{characterId}' is not present while rewinding its profile.");
                collection.UpdateProfile(owner, characterId, previousProfile);
            }

            else if (operation.Op == "collection.armor.delete")
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor deletion is missing its owner seat.");
                var id = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor deletion is missing its instance id.");
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor deletion is missing its definition id.");
                if (!collection.GetArmorInventory(owner).Contains(new ArmorInstanceId(id)))
                {
                    var restored = collection.CreateArmorInstance(owner, definitionId, id);
                    if (operation.ArmorProfile is { } profile) collection.UpdateArmorProfile(owner, restored.Id, profile);
                }
            }
            else if (operation.Op == "collection.armor.profile.update")
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor profile update is missing its owner seat.");
                var id = new ArmorInstanceId(operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor profile update is missing its instance id."));
                var previous = operation.PreviousArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its previous profile.");
                collection.UpdateArmorProfile(owner, id, previous);
            }
            else if (operation.Op == "collection.weapon.profile.update")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its owner seat.");
                var weaponId = new WeaponInstanceId(operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its weapon id."));
                var previousProfile = operation.PreviousWeaponProfile
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its previous profile.");
                collection.UpdateWeaponProfile(owner, weaponId, previousProfile);
            }
            else if (operation.Op == "collection.skill.create")
            {
                var owner = operation.Seat ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
                var instance = operation.SkillInstance
                    ?? throw new InvalidOperationException("Transcript skill creation is missing its instance snapshot.");
                if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
                    throw new InvalidOperationException("Transcript skill creation identity does not match its instance snapshot.");
                var library = collection.GetSkillInventory(owner);
                if (!library.Contains(instance.Id))
                    throw new InvalidOperationException($"Transcript-created skill scroll '{instance.Id}' is not present in the final collection.");
                collection.RemoveSkillInstance(owner, instance.Id);
            }
            else if (operation.Op == "collection.skill.delete")
            {
                var owner = operation.Seat ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
                var instance = operation.SkillInstance
                    ?? throw new InvalidOperationException("Transcript skill deletion is missing its instance snapshot.");
                if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
                    throw new InvalidOperationException("Transcript skill deletion identity does not match its instance snapshot.");
                var library = collection.GetSkillInventory(owner);
                if (library.Contains(instance.Id))
                    throw new InvalidOperationException($"Transcript-deleted skill scroll '{instance.Id}' cannot be restored because it is already present.");
                collection.SaveSkillInventory(owner, library.Add(instance.Validate()));
            }
            else if (operation.Op == "collection.skill.transfer")
            {
                var source = operation.SourceCharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its source character.");
                var target = operation.TargetCharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its target character.");
                var skillId = new SkillInstanceId(operation.SkillInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its scroll identity."));
                var owner = ResolveLegacySkillOwner(collection, source);
                if (!collection.TryGet(owner, target, out _) || !collection.GetSkillInventory(owner).Contains(skillId))
                    throw new InvalidOperationException($"Legacy transcript skill scroll '{skillId}' is not present in the shared seat inventory.");
            }
        }
    }

    private static PlayerSide ResolveLegacySkillOwner(PlayerCharacterCollectionStore collection, string? characterId)
    {
        if (!string.IsNullOrWhiteSpace(characterId))
        {
            if (collection.TryGet(PlayerSide.Player0, characterId, out _)) return PlayerSide.Player0;
            if (collection.TryGet(PlayerSide.Player1, characterId, out _)) return PlayerSide.Player1;
        }
        throw new InvalidOperationException("A legacy skill transcript operation cannot resolve its player-seat owner.");
    }

    private void ReplayCreateSkillInstance(HostTranscriptOperation operation)
        => ReplayCreateSkillInstance(
            _preparation ?? throw new InvalidOperationException("Skill scroll creation replay requires an active preparation."),
            _characterCollection,
            operation);

    private static void ReplayCreateSkillInstance(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var owner = operation.Seat
            ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
        var instance = operation.SkillInstance
            ?? throw new InvalidOperationException("Transcript skill creation is missing its instance snapshot.");
        if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
            throw new InvalidOperationException("Transcript skill creation identity does not match its instance snapshot.");

        var library = collection.GetSkillInventory(owner);
        if (library.Contains(instance.Id))
            throw new InvalidOperationException($"Transcript skill scroll '{instance.Id}' already exists in the seat inventory.");
        var updated = library.Add(instance.Validate());
        collection.SaveSkillInventory(owner, updated);
        preparation.RegisterSkillInventory(owner, updated);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayDeleteSkillInstance(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var owner = operation.Seat
            ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
        var skillId = operation.SkillInstanceId
            ?? throw new InvalidOperationException("Transcript skill deletion is missing its instance id.");
        var result = preparation.RemoveSkillInstance(owner, preparation.Revision, skillId);
        if (!result.Accepted)
            throw new InvalidOperationException($"Transcript skill deletion was rejected: {result.Reject}");
        collection.RemoveSkillInstance(owner, new SkillInstanceId(skillId));
    }

    private static void ReplaySkillInstanceTransfer(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var source = operation.SourceCharacterInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its source character.");
        var target = operation.TargetCharacterInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its target character.");
        var skillId = operation.SkillInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its scroll identity.");
        var owner = operation.Seat ?? ResolveLegacySkillOwner(collection, source);
        if (!collection.TryGet(owner, target, out _)
            || !collection.GetSkillInventory(owner).Contains(new SkillInstanceId(skillId)))
            throw new InvalidOperationException($"Legacy transcript skill transfer '{skillId}' cannot be resolved in the seat inventory.");
        // Legacy per-character transfers only changed the former ownership key. Schema 6 has
        // merged both inventories into the same seat-owned collection, so no inventory mutation
        // is performed during replay.
    }

    private static void ReplayTranscriptOperation(
        LocalDuelService replay,
        HostTranscriptOperation operation,
        int index)
    {
        switch (operation.Op)
        {
            case "concept.select":
                var ids = operation.Concepts
                    ?? throw new InvalidOperationException($"Transcript concept operation {index} is missing concept ids.");
                var selected = HostConceptCatalog.Resolve(
                    new HostConceptSelectionRequest
                    {
                        Battlefield = ids.GetValueOrDefault(HostConceptCatalog.BattlefieldSlot),
                        PhaseGraph = ids.GetValueOrDefault(HostConceptCatalog.PhaseGraphSlot),
                        Tempo = ids.GetValueOrDefault(HostConceptCatalog.TempoSlot),
                        Visibility = ids.GetValueOrDefault(HostConceptCatalog.VisibilitySlot),
                        RuleSet = ids.GetValueOrDefault(HostConceptCatalog.RuleSetSlot),
                        Protocol = ids.GetValueOrDefault(HostConceptCatalog.ProtocolSlot),
                    },
                    replay._concepts,
                    out var unknownSlot,
                    out var unknownId);
                if (selected is null)
                {
                    throw new InvalidOperationException(
                        $"Transcript concept operation {index} references unknown concept '{unknownId}' for '{unknownSlot}'.");
                }

                RequireTranscriptOperationAccepted(
                    replay.ApplyConcepts(new HostConceptSelectionRequest
                    {
                        Revision = replay.PreparationRevision,
                        Battlefield = ids.GetValueOrDefault(HostConceptCatalog.BattlefieldSlot),
                        PhaseGraph = ids.GetValueOrDefault(HostConceptCatalog.PhaseGraphSlot),
                        Tempo = ids.GetValueOrDefault(HostConceptCatalog.TempoSlot),
                        Visibility = ids.GetValueOrDefault(HostConceptCatalog.VisibilitySlot),
                        RuleSet = ids.GetValueOrDefault(HostConceptCatalog.RuleSetSlot),
                        Protocol = ids.GetValueOrDefault(HostConceptCatalog.ProtocolSlot),
                    }).Accepted,
                    operation,
                    index);
                break;
            case "collection.weapon.create":
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its instance id.");
                var definitionId = operation.WeaponDefinitionId
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its definition id.");
                var library = replay._characterCollection.GetWeaponInventory(owner);
                if (library.TryGet(new WeaponInstanceId(instanceId), out var existing))
                {
                    if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Transcript weapon '{instanceId}' already exists with a different definition.");
                }
                else
                {
                    replay._characterCollection.CreateWeaponInstance(owner, definitionId, instanceId, operation.WeaponSkillSlotInstanceIds);
                }
                replay._preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.weapon.delete":
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its instance id.");
                replay._characterCollection.RemoveWeaponInstance(owner, new WeaponInstanceId(instanceId));
                replay._preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.armor.create":
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor creation is missing its owner seat.");
                var id = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor creation is missing its instance id.");
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor creation is missing its definition id.");
                if (!replay._characterCollection.GetArmorInventory(owner).Contains(new ArmorInstanceId(id)))
                {
                    var created = replay._characterCollection.CreateArmorInstance(owner, definitionId, id);
                    replay._preparation?.RegisterArmorProfile(owner, created.Id.Value, created.Definition, created.Profile);
                }
                replay._preparation?.AdvanceRevisionForExternalMutation(); break;
            }
            case "collection.armor.delete":
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor deletion is missing its owner seat.");
                var id = new ArmorInstanceId(operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor deletion is missing its instance id."));
                replay._characterCollection.RemoveArmorInstance(owner, id);
                replay._preparation?.AdvanceRevisionForExternalMutation(); break;
            }
            case "collection.armor.profile.update":
                if (operation.Seat is not { } armorSeat || armorSeat != replay.ActivePreparationSeat()) throw new InvalidOperationException("Transcript armor profile update does not match the active seat.");
                var armorProfile = operation.ArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its profile.");
                var updatedArmor = replay._characterCollection.UpdateArmorProfile(armorSeat, new ArmorInstanceId(operation.ArmorInstanceId ?? ""), armorProfile);
                replay._preparation?.RegisterArmorProfile(armorSeat, updatedArmor.Id.Value, updatedArmor.Definition, updatedArmor.Profile);
                replay._preparation?.AdvanceRevisionForExternalMutation(); break;
            case "collection.skill.create":
                replay.ReplayCreateSkillInstance(operation);
                break;
            case "collection.skill.delete":
                ReplayDeleteSkillInstance(
                    replay._preparation ?? throw new InvalidOperationException("Skill deletion replay requires preparation."),
                    replay._characterCollection,
                    operation);
                break;
            case "collection.skill.transfer":
                ReplaySkillInstanceTransfer(
                    replay._preparation ?? throw new InvalidOperationException("Skill transfer replay requires preparation."),
                    replay._characterCollection,
                    operation);
                break;
            case "collection.profile.update":
                replay.UpdateCharacterProfile(new HostCharacterProfileUpdateRequest
                {
                    Revision = replay.PreparationRevision,
                    CharacterInstanceId = operation.CharacterInstanceId ?? "",
                    Profile = operation.CharacterProfile,
                });
                break;
            case "collection.weapon.profile.update":
                if (operation.Seat is not { } weaponProfileSeat || weaponProfileSeat != replay.ActivePreparationSeat())
                    throw new InvalidOperationException($"Transcript weapon profile update {index} does not match the authoritative active seat.");
                replay.UpdateWeaponProfile(new HostWeaponProfileUpdateRequest
                {
                    Revision = replay.PreparationRevision,
                    WeaponInstanceId = operation.WeaponInstanceId ?? "",
                    Profile = operation.WeaponProfile,
                });
                break;
            case "collection.transfer":
                if (operation.FromSeat is not { } transferSource || transferSource != replay.ActivePreparationSeat())
                    throw new InvalidOperationException($"Transcript character transfer {index} does not match the authoritative active source seat.");
                var expectedTransferTarget = transferSource == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
                if (operation.ToSeat != expectedTransferTarget)
                    throw new InvalidOperationException($"Transcript character transfer {index} does not target the opposite seat.");
                RequireTranscriptOperationAccepted(
                    replay.TransferCharacter(new HostCharacterTransferRequest
                    {
                        Revision = replay.PreparationRevision,
                        CharacterInstanceId = operation.CharacterInstanceId ?? "",
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.setSlot":
                RequireTranscriptOperationAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetSlot,
                        Revision = replay.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                        Selection = operation.Selection,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.clearSlot":
                RequireTranscriptOperationAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ClearSlot,
                        Revision = replay.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.setPosition":
                RequireTranscriptOperationAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetPosition,
                        Revision = replay.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                        Cell = operation.Cell,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.configureSkillOrders":
                RequireTranscriptOperationAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ConfigureSkillOrders,
                        Revision = replay.PreparationRevision,
                        SkillInstanceId = operation.SkillInstanceId,
                        SkillOrders = operation.SkillOrders,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.lock":
                RequireTranscriptOperationAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.Lock,
                        Revision = replay.PreparationRevision,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "handoff":
                if (!replay._hotSeat || replay._session is null)
                {
                    throw new InvalidOperationException(
                        $"Transcript operation {index} (handoff) is invalid outside an active hot-seat battle.");
                }

                var previousSeat = replay._activeSeat;
                replay.Handoff();
                if (replay._activeSeat == previousSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript operation {index} (handoff) does not match the authoritative pending seat.");
                }

                break;
            case "intent":
                if (operation.Kind is not { } kind)
                {
                    throw new InvalidOperationException($"Transcript intent operation {index} is missing kind.");
                }

                if (operation.Seat is not { } recordedSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript intent operation {index} is missing seat.");
                }

                if (replay._hotSeat && recordedSeat != replay._activeSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript intent operation {index} uses seat {recordedSeat} while hot-seat authority is assigned to {replay._activeSeat}.");
                }

                if (replay._session is null)
                {
                    if (kind != IntentKind.BeginBattle)
                    {
                        throw new InvalidOperationException(
                            $"Transcript operation {index} requires a started battle.");
                    }

                    var began = replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.BeginBattle,
                        Revision = replay.PreparationRevision,
                    });
                    RequireTranscriptOperationAccepted(
                        began.Accepted && began.Ack?.Accepted == true,
                        operation,
                        index);
                    break;
                }

                var ack = replay.SubmitForSeat(recordedSeat, new HostIntentRequest
                {
                    Kind = kind,
                    Plan = operation.Plan,
                    UnitId = operation.UnitId,
                    NewTarget = operation.NewTarget,
                }).Ack;
                RequireTranscriptOperationAccepted(ack.Accepted, operation, index);
                break;
            default:
                throw new ArgumentException(
                    $"Unknown transcript operation '{operation.Op}' at {index}.");
        }
    }

    private static void RequireTranscriptOperationAccepted(
        bool accepted,
        HostTranscriptOperation operation,
        int index)
    {
        if (!accepted)
        {
            throw new InvalidOperationException(
                $"Transcript operation {index} ({operation.Op}) was rejected during replay.");
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
        _preparation = null;
    }

    /// <summary>
    /// Local hot-seat device handoff. The pending seat is taken from the authoritative battle
    /// view, never from a browser-supplied identity; the private draft id is dropped so the next
    /// seat starts clean. No-op when there is no pending actor.
    /// </summary>
    public HostStateDto Handoff()
    {
        lock (_gate)
        {
            if (_hotSeat && _session is not null)
            {
                var spectator = _session.GetView(ViewerScope.Spectator);
                var pending = spectator.Battle.Units.FirstOrDefault(
                    unit => unit.UnitId == spectator.Battle.PendingUnitId);
                if (pending is not null && pending.Side != _activeSeat)
                {
                    _activeSeat = pending.Side;
                    _draftId = null;
                    _transcript.RecordHandoff();
                }
            }

            return Snapshot();
        }
    }

    private HostStateDto Snapshot()
    {
        var (state, effectiveDraftId) = HostStateSnapshotter.Snapshot(CurrentState());
        _draftId = effectiveDraftId;
        if (_preparation is not null && _preparation.Stage is (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
        {
            var owner = ActivePreparationSeat();
            state = state with
            {
                CharacterCollection = new HostCharacterCollectionDto(owner, _characterCollection.GetFor(owner), _characterCollection.GetWeaponsFor(owner), _characterCollection.LoadWarning, _characterCollection.GetArmorsFor(owner)),
            };
        }
        return state;
    }

    private void RestoreSkillInventories() => RestoreSkillInventories(_preparation, _characterCollection);

    private void RestoreSkillInventories(PreparationSession? preparation)
        => RestoreSkillInventories(preparation, _characterCollection);

    private static void RestoreSkillInventories(
        PreparationSession? preparation,
        PlayerCharacterCollectionStore collection)
    {
        if (preparation is null)
            return;

        foreach (var seat in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var character in collection.GetFor(seat))
            {
                if (character.Profile is not null)
                    preparation.RegisterCharacterProfile(seat, character.CharacterInstanceId, character.RoleId, character.Profile);
            }
            foreach (var weapon in collection.GetWeaponInventory(seat).Instances)
                preparation.RegisterWeaponProfile(seat, weapon.Id.Value, weapon.Definition, weapon.Profile);
            foreach (var armor in collection.GetArmorInventory(seat).Instances)
                preparation.RegisterArmorProfile(seat, armor.Id.Value, armor.Definition, armor.Profile);
            preparation.RestoreSkillInventory(seat, collection.GetSkillInventory(seat));
        }
    }

    private PlayerSide ActivePreparationSeat()
        => _preparation?.Stage switch
        {
            PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
            PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
            _ => throw new InvalidOperationException("There is no active preparation seat."),
        };

    private HostSessionState CurrentState()
        => new(_content, _session, _preparation, _seed, _aiNote, _draftId, _activeSeat, _hotSeat, _concepts);

    private AuthoritySession RequireBattleSession()
        => _session ?? throw new InvalidOperationException("Battle has not started; complete preparation first.");

    private HostDraftResponse ConfirmDraft(HostDraftOperation operation, string draftId)
    {
        var session = RequireBattleSession();
        var view = session.GetActionDraftView(_activeSeat, draftId);
        if (view is null)
        {
            return Reject(operation, HostDraftRejectCode.DraftNotOpen);
        }

        _draftId = view.DraftId;
        if (view.Depth == 0)
        {
            return Reject(operation, HostDraftRejectCode.EmptyDraft);
        }

        var ack = session.ConfirmActionDraft(
            _activeSeat,
            draftId,
            intentId: $"host-{SeatTag(_activeSeat)}-{++_intentCounter}",
            expectedRevision: session.Revision);
        if (ack.Accepted)
        {
            _transcript.RecordIntent(
                _activeSeat,
                IntentKind.SubmitPlan,
                new ActionPlan { Steps = view.Steps.ToArray() },
                unitId: null,
                newTarget: null);
            _draftId = null;
            if (!_hotSeat && !_transcript.Suppress)
            {
                DriveAi();
            }
        }

        return new HostDraftResponse(operation, ack.Accepted, null, null, ack, Snapshot());
    }

    private HostDraftResponse MapDraftResult(HostDraftOperation operation, ActionDraftResult result)
    {
        if (result.Draft is not null)
        {
            _draftId = result.Draft.DraftId;
        }

        return new HostDraftResponse(
            operation,
            result.Accepted,
            MapReject(result.Reject),
            result.ActionReject,
            null,
            Snapshot());
    }

    private HostDraftResponse Reject(HostDraftOperation operation, HostDraftRejectCode reject)
        => new(operation, false, reject, null, null, Snapshot());

    private HostPreparationResponse PreparationReject(HostPreparationOperation operation, PreparationRejectCode reject)
        => new(operation, false, reject, null, Snapshot());

    private static HostDraftRejectCode? MapReject(ActionDraftRejectCode? reject)
        => reject switch
        {
            null => null,
            ActionDraftRejectCode.SessionNotActive => HostDraftRejectCode.SessionNotActive,
            ActionDraftRejectCode.NoPendingActor => HostDraftRejectCode.NoPendingActor,
            ActionDraftRejectCode.NotYourTurn => HostDraftRejectCode.NotYourTurn,
            ActionDraftRejectCode.DraftNotOpen => HostDraftRejectCode.DraftNotOpen,
            ActionDraftRejectCode.DraftNotOwned => HostDraftRejectCode.DraftNotOwned,
            ActionDraftRejectCode.InvalidDepth => HostDraftRejectCode.InvalidDepth,
            ActionDraftRejectCode.MalformedStep => HostDraftRejectCode.MalformedStep,
            ActionDraftRejectCode.SeatNotBound => HostDraftRejectCode.SeatNotBound,
            _ => throw new ArgumentOutOfRangeException(nameof(reject), reject, "Unmapped draft rejection."),
        };

    private static string SeatTag(PlayerSide seat)
        => seat == PlayerSide.Player0 ? "p0" : "p1";

    private string NextFixtureIntentId() => $"host-begin-{++_intentCounter}";

    /// <summary>
    /// Drives the AI through the same InvokeController → SubmitIntent path as any controller.
    /// Stops when the AI waits (typically the human's unit is pending) or the session leaves Active.
    /// </summary>
    private void DriveAi()
    {
        var session = RequireBattleSession();
        _aiNote = null;
        for (var i = 0; i < 2000; i++)
        {
            if (session.Status != AuthoritySessionStatus.Active)
            {
                return;
            }

            var invocation = session.InvokeController(PlayerSide.Player1);
            if (invocation.Intent is null)
            {
                return;
            }

            if (invocation.Ack is null || !invocation.Ack.Accepted)
            {
                _aiNote = $"AI intent rejected: {invocation.Ack?.Reject}/{invocation.Ack?.ActionReject?.Code}";
                return;
            }

            if (invocation.Intent is { } aiIntent)
            {
                _transcript.RecordIntent(PlayerSide.Player1, aiIntent.Kind, aiIntent.Plan, aiIntent.UnitId, aiIntent.NewTarget);
            }
        }

        _aiNote = "AI loop bound reached.";
    }
}
