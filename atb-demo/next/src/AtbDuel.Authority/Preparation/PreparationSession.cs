using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// 由 Authority 持有的战前准备会话，负责玩家阵容、装备、技能槽安装、
/// 技能订单配置、阵位、锁定、揭示，以及一次性编译
/// 为真实 AuthoritySession。全部状态均为私有；调用方只能获取按席位过滤的视图。
/// </summary>
public sealed class PreparationSession
{
    public const int SupportedWeaponsPerUnit = 2;
    public const int MaxOrderRequirements = 9;
    public const long MaxOrderTotalJars = 99;

    /// <summary>
    /// 席位阵容中由单个角色个体拥有的装配关系，包含装备与技能槽安装。
    /// 它不包含部署信息（阵容槽位索引、战场位置）；部署属于
    /// 由 <see cref="_deployments"/> 单独持有的关系。
    /// </summary>
    private sealed record Composition(
        string CharacterInstanceId,
        string RoleId,
        string? CurrentWeaponId,
        string? ReserveWeaponId,
        string? CurrentWeaponInstanceId,
        string? ReserveWeaponInstanceId,
        IReadOnlyList<PreparationProducerSelection> Producers,
        IReadOnlyList<PreparationWorkbenchSelection> Workbenches,
        IReadOnlyList<SkillInstanceId> CharacterSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> CurrentWeaponSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> ReserveWeaponSkillInstanceIds,
        IReadOnlyList<string> ArmorIds,
        IReadOnlyList<string> ArmorInstanceIds)
    {
        public IEnumerable<SkillInstanceId> AllSkillIds =>
            CharacterSkillInstanceIds.Concat(CurrentWeaponSkillInstanceIds).Concat(ReserveWeaponSkillInstanceIds);
    }

    private readonly ContentPackV2 _content;
    private readonly Dictionary<string, RoleCoreDefinition> _roles;
    private readonly Dictionary<string, WeaponDefinition> _weapons;
    private readonly Dictionary<string, ArmorDefinition> _armors;
    private readonly BattlefieldDefinition _battlefield;
    private readonly PhaseGraphDefinition _phaseGraph;
    private readonly TempoDefinition _tempo;
    private readonly VisibilityDefinition _visibility;
    private readonly RuleSetDefinition _ruleSet;
    private readonly int[] _seatCapacity;
    private readonly int[] _seatUnitOffset;
    private readonly int _maxSeatsPerSide;
    // 每个角色个体只有一份装配关系；在席位范围内以角色个体 ID 为键。
    private readonly Dictionary<string, Composition>[] _compositions;
    // 部署关系记录每个阵容槽位由哪个角色个体占据。槽位本身不拥有
    // 装备或配置。
    private readonly string?[][] _deployments;
    // 阵位是由 Authority 单独持有的关系；阵容身份与装配配置都不拥有战场位置。
    private readonly int?[][] _positions;
    // 技能个体归玩家席位所有。角色/武器装配只保存
    // 指向该库存的安装引用。
    private readonly SkillLibrary[] _skillInventories;
    private readonly Dictionary<string, CharacterInstanceProfile>[] _characterProfiles;
    private readonly Dictionary<string, WeaponInstanceProfile>[] _weaponProfiles;
    private sealed record ArmorProfileRegistration(ArmorDefinition Definition, ArmorInstanceProfile Profile);
    private readonly Dictionary<string, ArmorProfileRegistration>[] _armorProfiles;
    private readonly Dictionary<string, SkillDefinition> _skills;
    private readonly bool[] _locked = [false, false];
    private readonly PreparationProtocolDefinition _protocol;
    private PreparationNode _node;
    private long _revision;

    private PreparationSession(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition battlefield,
        PreparationProtocolDefinition protocol,
        PhaseGraphDefinition phaseGraph,
        TempoDefinition tempo,
        VisibilityDefinition visibility,
        RuleSetDefinition ruleSet)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Ruleset is null
            || content.Ruleset.WeaponsPerUnit != SupportedWeaponsPerUnit
            || content.Ruleset.OrderSchedulerBudget <= 0)
        {
            throw new InvalidOperationException(
                "Preparation requires two weapon slots on each unit and a positive scheduler budget.");
        }

        _battlefield = battlefield ?? throw new ArgumentNullException(nameof(battlefield));
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        _phaseGraph = phaseGraph ?? throw new ArgumentNullException(nameof(phaseGraph));
        _tempo = tempo ?? throw new ArgumentNullException(nameof(tempo));
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _ruleSet = ruleSet ?? throw new ArgumentNullException(nameof(ruleSet));
        _node = _protocol.Initial;
        _seatCapacity =
        [
            battlefield.SeatCapacity(BattlefieldSide.Player0),
            battlefield.SeatCapacity(BattlefieldSide.Player1),
        ];
        if (_seatCapacity[0] < 1 || _seatCapacity[1] < 1)
        {
            throw new InvalidOperationException("Preparation requires at least one deployable seat per side on the battlefield.");
        }

        _seatUnitOffset = [0, _seatCapacity[0]];
        _maxSeatsPerSide = Math.Max(_seatCapacity[0], _seatCapacity[1]);

        _content = content;
        Seed = seed;
        ContentHash = ContentPackV2Codec.ComputeHash(content);
        _roles = content.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _weapons = content.Weapons.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _armors = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
        _skills = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        _skillInventories =
        [
            SkillInventoryFactory.BuildFresh("seat:Player0", content.Skills),
            SkillInventoryFactory.BuildFresh("seat:Player1", content.Skills),
        ];
        _characterProfiles =
        [
            new Dictionary<string, CharacterInstanceProfile>(StringComparer.Ordinal),
            new Dictionary<string, CharacterInstanceProfile>(StringComparer.Ordinal),
        ];
        _weaponProfiles =
        [
            new Dictionary<string, WeaponInstanceProfile>(StringComparer.Ordinal),
            new Dictionary<string, WeaponInstanceProfile>(StringComparer.Ordinal),
        ];
        _armorProfiles =
        [
            new Dictionary<string, ArmorProfileRegistration>(StringComparer.Ordinal),
            new Dictionary<string, ArmorProfileRegistration>(StringComparer.Ordinal),
        ];
        _compositions =
        [
            new Dictionary<string, Composition>(StringComparer.Ordinal),
            new Dictionary<string, Composition>(StringComparer.Ordinal),
        ];
        _deployments =
        [
            new string?[_seatCapacity[0]],
            new string?[_seatCapacity[1]],
        ];
        _positions =
        [
            new int?[_seatCapacity[0]],
            new int?[_seatCapacity[1]],
        ];
    }

    public static PreparationSession Create(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition? battlefield = null,
        PreparationProtocolDefinition? protocol = null,
        PhaseGraphDefinition? phaseGraph = null,
        TempoDefinition? tempo = null,
        VisibilityDefinition? visibility = null,
        RuleSetDefinition? ruleSet = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Pack is null
            || content.Roles is null
            || content.Weapons is null
            || content.Skills is null)
        {
            throw new InvalidOperationException("Content pack is incomplete for preparation.");
        }

        foreach (var role in content.Roles)
        {
            // World 为 null 是合法角色形态（未启用资源系统）；只有 World 存在时，
            // 才要求其数据足以构建内嵌资源域。
            if (role?.World is { } world
                && (world.Producer is null || world.Workbench is null))
            {
                throw new InvalidOperationException($"Role '{role.Id}' has an incomplete embedded resource-world construct.");
            }
        }

        if (content.Roles.Any(role => string.IsNullOrWhiteSpace(role.Id))
            || content.Roles.Select(role => role.Id).Distinct(StringComparer.Ordinal).Count() != content.Roles.Count)
        {
            throw new InvalidOperationException("Each role must have a unique non-empty id.");
        }

        var field = battlefield ?? BattlefieldDefinition.Linear(content.Ruleset.CellsPerSide);
        return new PreparationSession(
            content,
            seed,
            field,
            protocol ?? PreparationProtocolDefinition.Standard,
            phaseGraph ?? PhaseGraphDefinition.Standard,
            tempo ?? TempoDefinition.Standard,
            visibility ?? VisibilityDefinition.Standard,
            ruleSet ?? RuleSetDefinition.Standard);
    }

    public string ContentHash { get; }

    public ulong Seed { get; }

    public ContentRuleset Ruleset => _content.Ruleset;

    public PreparationStage Stage => (PreparationStage)(int)_node;

    public PreparationProtocolDefinition Protocol => _protocol;

    public PlayerSide? InitialActingSeat =>
        _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer0)
            ? PlayerSide.Player0
            : _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer1)
                ? PlayerSide.Player1
                : null;
    public BattlefieldDefinition Battlefield => _battlefield;
    public PhaseGraphDefinition PhaseGraph => _phaseGraph;
    public TempoDefinition Tempo => _tempo;
    public VisibilityDefinition Visibility => _visibility;
    public RuleSetDefinition RuleSet => _ruleSet;

    private bool IsConsumed => _protocol.Allows(_node, PreparationCapability.Consumed);
    private bool IsRevealed => _protocol.Allows(_node, PreparationCapability.Reveal);
    private bool IsDrafting => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        || _protocol.Allows(_node, PreparationCapability.DraftPlayer1);
    private PlayerSide? DraftingSeat => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        ? PlayerSide.Player0
        : _protocol.Allows(_node, PreparationCapability.DraftPlayer1)
            ? PlayerSide.Player1
            : null;

    public long Revision => _revision;

    /// <summary>当 Host 修改库存数据时，推进乐观并发控制令牌。</summary>
    public void AdvanceRevisionForExternalMutation() => _revision++;

    /// <summary>返回席位拥有的库存。带角色参数的重载仅为保持旧调用方兼容而保留。</summary>
    public SkillLibrary GetSkillInventory(PlayerSide seat) => _skillInventories[SeatIndex(seat)];

    public SkillLibrary GetSkillInventory(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character context is required.", nameof(characterInstanceId));
        return GetSkillInventory(seat);
    }

    /// <summary>席位开始准备草稿前，恢复该席位的完整库存。</summary>
    public void RestoreSkillInventory(PlayerSide seat, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex].Any(id => id is not null))
            throw new InvalidOperationException("Skill inventory can only be restored before the seat begins its draft.");
        var otherSeatIds = _skillInventories[1 - seatIndex].Instances.Select(instance => instance.Id).ToHashSet();
        if (inventory.Instances.Any(instance => otherSeatIds.Contains(instance.Id)))
            throw new InvalidOperationException("A skill instance identity cannot be owned by more than one seat.");
        _skillInventories[seatIndex] = inventory;
    }

    /// <summary>旧数据迁移适配器：将原先按角色划分的技能库合并为一个席位库存。</summary>
    public void RestoreSkillLibraries(PlayerSide seat, IReadOnlyDictionary<string, SkillLibrary> libraries)
    {
        ArgumentNullException.ThrowIfNull(libraries);
        var instances = libraries.Values.SelectMany(library => library.Instances)
            .GroupBy(instance => instance.Id).Select(group => group.First()).ToArray();
        RestoreSkillInventory(seat, new SkillLibrary(instances));
    }

    /// <summary>席位处于准备阶段时，注册一个角色个体已持久化的本体 Profile。</summary>
    public void RegisterCharacterProfile(
        PlayerSide seat,
        string characterInstanceId,
        string roleId,
        CharacterInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a profile.", nameof(characterInstanceId));
        if (!_roles.TryGetValue(roleId, out var role))
            throw new ArgumentException($"Unknown role template '{roleId}'.", nameof(roleId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Character profiles can only be registered while the seat is drafting.");
        var normalized = profile.Validate(
            role,
            _content.Shapes,
            _content.WeaponCategories.Select(category => category.Id).ToArray());
        _characterProfiles[seatIndex][characterInstanceId] = normalized;
    }


    /// <summary>注册席位库存中一个可编辑武器个体的 Profile，供准备编译使用。</summary>
    public void RegisterWeaponProfile(
        PlayerSide seat,
        string weaponInstanceId,
        WeaponDefinition definition,
        WeaponInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(weaponInstanceId))
            throw new ArgumentException("A weapon instance id is required for a profile.", nameof(weaponInstanceId));
        if (!_weapons.TryGetValue(definition.Id, out var known) || known != definition)
            throw new ArgumentException($"Unknown weapon definition '{definition.Id}'.", nameof(definition));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Weapon profiles can only be registered while the seat is drafting.");
        _weaponProfiles[seatIndex][weaponInstanceId] = profile.Validate(definition);
    }


    /// <summary>注册席位库存中一个防具个体的 Profile，供准备编译使用。</summary>
    public void RegisterArmorProfile(
        PlayerSide seat,
        string armorInstanceId,
        ArmorDefinition definition,
        ArmorInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(armorInstanceId))
            throw new ArgumentException("An armor instance id is required for a profile.", nameof(armorInstanceId));
        if (!_armors.TryGetValue(definition.Id, out var known) || known != definition)
            throw new ArgumentException($"Unknown armor definition '{definition.Id}'.", nameof(definition));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Armor profiles can only be registered while the seat is drafting.");
        _armorProfiles[seatIndex][armorInstanceId] = new ArmorProfileRegistration(definition, profile.Validate(definition));
    }

    /// <summary>角色所有权移交时，从原席位移除该角色的 Profile 注册。</summary>
    public bool UnregisterCharacterProfile(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a profile.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Character profiles can only be removed while the seat is drafting.");
        return _characterProfiles[seatIndex].Remove(characterInstanceId);
    }

    /// <summary>席位处于准备阶段时，替换该席位拥有的技能库存。</summary>
    public void RegisterSkillInventory(PlayerSide seat, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill inventories can only be changed while the seat is drafting.");
        var otherIds = _skillInventories[1 - seatIndex].Instances.Select(instance => instance.Id).ToHashSet();
        if (library.Instances.Any(instance => otherIds.Contains(instance.Id)))
            throw new InvalidOperationException("A skill instance identity cannot be owned by more than one seat.");
        _skillInventories[seatIndex] = library;
    }

    /// <summary>旧调用方兼容适配器；技能库存归席位所有，不归某个角色所有。</summary>
    public void RegisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId, SkillLibrary library)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character context is required.", nameof(characterInstanceId));
        RegisterSkillInventory(seat, library);
    }

    /// <summary>角色移交不会转移或注销玩家独立拥有的技能库存。</summary>
    public bool UnregisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character context is required.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill inventories can only be changed while the seat is drafting.");
        return true;
    }

    public bool IsCharacterDeployed(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            return false;
        var seatIndex = SeatIndex(seat);
        return _deployments[seatIndex].Any(id => string.Equals(id, characterInstanceId, StringComparison.Ordinal));
    }

    public bool ContainsSkillInstance(PlayerSide seat, string skillInstanceId)
        => !string.IsNullOrWhiteSpace(skillInstanceId)
            && _skillInventories[SeatIndex(seat)].Contains(new SkillInstanceId(skillInstanceId));

    /// <summary>旧版适配器：报告技能是否属于席位库存，不将其解释为角色所有。</summary>
    public bool TryResolveSkillLibraryOwner(PlayerSide seat, string skillInstanceId, out string characterInstanceId)
    {
        characterInstanceId = string.Empty;
        return ContainsSkillInstance(seat, skillInstanceId);
    }

    /// <summary>生成一个已保存阵容槽位的快照，供 Host 持久化。</summary>
    public PreparationSlotSelection GetSelection(PlayerSide seat, int slotIndex)
    {
        var seatIndex = SeatIndex(seat);
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex])
            throw new ArgumentOutOfRangeException(nameof(slotIndex));

        var characterInstanceId = _deployments[seatIndex][slotIndex]
            ?? throw new InvalidOperationException("The requested preparation slot is empty.");
        var selection = _compositions[seatIndex][characterInstanceId];
        return new PreparationSlotSelection(
            selection.RoleId,
            _positions[seatIndex][slotIndex] ?? 0,
            selection.CurrentWeaponId,
            selection.ReserveWeaponId,
            selection.Producers,
            selection.Workbenches,
            selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CharacterInstanceId,
            selection.CurrentWeaponInstanceId,
            selection.ReserveWeaponInstanceId,
            selection.ArmorIds,
            selection.ArmorInstanceIds.Count == 0 ? null : selection.ArmorInstanceIds);
    }

    public PreparationView GetCurrentView()
    {
        var acting = DraftingSeat;
        if (acting is not null)
        {
            var seatIndex = acting == PlayerSide.Player0 ? 0 : 1;
            var slots = new List<PreparationDraftSlotView>(_seatCapacity[seatIndex]);
            for (var i = 0; i < _seatCapacity[seatIndex]; i++)
            {
                if (_deployments[seatIndex][i] is not { } deployedCharacterId)
                {
                    slots.Add(new PreparationDraftSlotView(i, null, null, null, null, null, null, null));
                }
                else
                {
                    var selection = _compositions[seatIndex][deployedCharacterId];
                    slots.Add(new PreparationDraftSlotView(
                        i,
                        selection.RoleId,
                        _positions[seatIndex][i],
                        selection.CurrentWeaponId,
                        selection.ReserveWeaponId,
                        _roles[selection.RoleId].Name,
                        selection.CurrentWeaponId is null ? null : _weapons[selection.CurrentWeaponId].Name,
                        selection.ReserveWeaponId is null ? null : _weapons[selection.ReserveWeaponId].Name,
                        selection.Producers,
                        selection.Workbenches,
                        selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        $"character:{selection.CharacterInstanceId}",
                        selection.CurrentWeaponInstanceId,
                        selection.ReserveWeaponInstanceId,
                        selection.CharacterInstanceId,
                        selection.ArmorIds,
                        selection.ArmorIds.Select(id => _armors.TryGetValue(id, out var armor) ? armor.Name : id).ToArray(),
                        selection.ArmorInstanceIds.Count == 0 ? null : selection.ArmorInstanceIds)
                    {
                        EffectiveAttributes = BuildEffectiveAttributesView(seatIndex, selection),
                    });
                }
            }

            return new PreparationView(Stage, _revision, acting, _locked[0], _locked[1], slots, [], false, _maxSeatsPerSide, _battlefield, [], _protocol.Id)
            {
                InitialActingSeat = InitialActingSeat,
                SkillInventory = new PreparationSeatSkillInventoryView(
                    acting ?? (seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1),
                    BuildSkillInstanceViews(_skillInventories[seatIndex])),
            };
        }

        var revealed = BuildRevealedSlots();
        return new PreparationView(Stage, _revision, null, _locked[0], _locked[1], [], revealed, IsRevealed, _maxSeatsPerSide, _battlefield, [], _protocol.Id)
        {
            InitialActingSeat = InitialActingSeat,
        };
    }

    /// <summary>按席位读取；准备阶段只有当前行动席位可以读取自己的草稿。</summary>
    public PreparationView GetView(PlayerSide viewer)
    {
        if (DraftingSeat is { } draftingSeat && viewer != draftingSeat)
        {
            throw new InvalidOperationException("Preparation drafts are visible only to the acting seat.");
        }

        return GetCurrentView();
    }

    /// <summary>
    /// 保存一个阵容槽位：角色个体、两个武器个体（允许使用相同模板，
    /// 但不允许重复使用同一武器个体）、生产器/工作台，以及安装在
    /// 角色/当前武器/备用武器槽位中的具体技能个体。若技能已安装在
    /// 同一席位的其他槽位，则会立即从原槽位移出。
    /// </summary>
    public PreparationCommandResult SetSlot(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        PreparationSlotSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        if (!_roles.TryGetValue(selection.RoleId ?? string.Empty, out var role))
        {
            return Reject(PreparationRejectCode.UnknownRole);
        }

        var seatIndex = SeatIndex(seat);
        var characterInstanceId = selection.CharacterInstanceId?.Trim();
        if (string.IsNullOrWhiteSpace(characterInstanceId))
        {
            return Reject(PreparationRejectCode.UnknownCharacter);
        }
        var effectiveRole = _characterProfiles[seatIndex].TryGetValue(characterInstanceId, out var profile)
            ? profile.ApplyTo(role)
            : role;

        // 武器 ID 为空是合法状态：角色在该槽位不装备武器。
        // 非空 ID 必须能解析到已知模板，并符合该角色个体可编辑的
        // 武器类别限制。候选投影也会呈现相同规则。
        var current = FindWeapon(selection.CurrentWeaponId, out var currentWeaponReject);
        if (currentWeaponReject is not null)
        {
            return Reject(currentWeaponReject.Value);
        }
        if (current is not null
            && !effectiveRole.WeaponCategories.Contains(current.Category, StringComparer.Ordinal))
        {
            return Reject(PreparationRejectCode.WeaponNotAllowed);
        }

        var reserve = FindWeapon(selection.ReserveWeaponId, out var reserveWeaponReject);
        if (reserveWeaponReject is not null)
        {
            return Reject(reserveWeaponReject.Value);
        }
        if (reserve is not null
            && !effectiveRole.WeaponCategories.Contains(reserve.Category, StringComparer.Ordinal))
        {
            return Reject(PreparationRejectCode.WeaponNotAllowed);
        }

        if (!TryResolveLoadout(effectiveRole, selection, out var producers, out var workbenches))
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        string? currentWeaponInstanceId = current is null
            ? null
            : string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId)
                ? $"weapon:{Guid.NewGuid():N}"
                : selection.CurrentWeaponInstanceId.Trim();
        string? reserveWeaponInstanceId = reserve is null
            ? null
            : string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId)
                ? $"weapon:{Guid.NewGuid():N}"
                : selection.ReserveWeaponInstanceId.Trim();
        if (currentWeaponInstanceId is not null
            && reserveWeaponInstanceId is not null
            && string.Equals(currentWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal))
        {
            return Reject(PreparationRejectCode.DuplicateWeapon);
        }

        var deployments = _deployments[seatIndex];
        for (var i = 0; i < deployments.Length; i++)
        {
            if (i == slotIndex || deployments[i] is not { } otherId)
            {
                continue;
            }

            if (string.Equals(otherId, characterInstanceId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateCharacter);
            }

            var other = _compositions[seatIndex][otherId];
            // 角色模板是可重复使用的原型，不是唯一阵容身份。不同角色个体
            // 可以引用同一个角色模板；只有重复使用同一角色个体才会被拒绝。
            if (WeaponsClash(other, currentWeaponInstanceId) || WeaponsClash(other, reserveWeaponInstanceId))
            {
                return Reject(PreparationRejectCode.DuplicateWeapon);
            }
        }

        static bool WeaponsClash(Composition other, string? instanceId)
            => instanceId is not null
               && (string.Equals(other.CurrentWeaponInstanceId, instanceId, StringComparison.Ordinal)
                   || string.Equals(other.ReserveWeaponInstanceId, instanceId, StringComparison.Ordinal));

        var armorInstanceIds = (selection.ArmorInstanceIds ?? []).ToArray();
        IReadOnlyList<string> armorIds;
        if (selection.ArmorInstanceIds is not null)
        {
            var resolvedArmorIds = new List<string>(armorInstanceIds.Length);
            var seenArmorInstances = new HashSet<string>(StringComparer.Ordinal);
            foreach (var instanceId in armorInstanceIds)
            {
                if (string.IsNullOrWhiteSpace(instanceId)
                    || !seenArmorInstances.Add(instanceId)
                    || !_armorProfiles[seatIndex].TryGetValue(instanceId, out var armorProfile))
                    return Reject(PreparationRejectCode.UnknownArmor);
                resolvedArmorIds.Add(armorProfile.Definition.Id);
            }
            armorIds = resolvedArmorIds;
        }
        else
        {
            armorIds = selection.ArmorIds ?? effectiveRole.Defaults?.ArmorIds ?? [];
        }

        var seenArmors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var armorId in armorIds)
        {
            if (string.IsNullOrWhiteSpace(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
            if (!seenArmors.Add(armorId))
            {
                return Reject(PreparationRejectCode.DuplicateArmor);
            }
            if (!_armors.ContainsKey(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
        }

        if (!TryResolveSkillAssignments(
                seatIndex,
                characterInstanceId,
                effectiveRole,
                current,
                reserve,
                selection,
                out var characterSkillIds,
                out var currentWeaponSkillIds,
                out var reserveWeaponSkillIds,
                out var skillReject))
        {
            return Reject(skillReject);
        }

        // 同一席位库存中的一个技能个体，只能安装到一个角色或武器
        // 槽位中；不能通过分配给另一个宿主来复制同一技能实例。
        var installedElsewhere = _compositions[seatIndex].Values
            .Where(item => !string.Equals(item.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
            .SelectMany(item => item.AllSkillIds)
            .ToHashSet();
        if (characterSkillIds.Concat(currentWeaponSkillIds).Concat(reserveWeaponSkillIds)
            .Any(installedElsewhere.Contains))
            return Reject(PreparationRejectCode.SkillAlreadyInstalled);
        var armorInstalledElsewhere = _compositions[seatIndex].Values
            .Where(item => !string.Equals(item.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
            .SelectMany(item => item.ArmorInstanceIds)
            .ToHashSet(StringComparer.Ordinal);
        if (armorInstanceIds.Any(armorInstalledElsewhere.Contains))
            return Reject(PreparationRejectCode.DuplicateArmor);

        _compositions[seatIndex][characterInstanceId] = new Composition(
            characterInstanceId,
            role.Id,
            current?.Id,
            reserve?.Id,
            currentWeaponInstanceId,
            reserveWeaponInstanceId,
            producers,
            workbenches,
            characterSkillIds,
            currentWeaponSkillIds,
            reserveWeaponSkillIds,
            armorIds,
            armorInstanceIds);
        _deployments[seatIndex][slotIndex] = characterInstanceId;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 替换一个已拥有技能个体的完整订单槽列表。每个订单个体
    /// 都保存玩家独立配置的资源需求和启用状态；其他技能个体
    /// 的订单配置保持不变。
    /// </summary>
    public PreparationCommandResult ConfigureSkillOrders(
        PlayerSide seat,
        long expectedRevision,
        string skillInstanceId,
        IReadOnlyList<SkillOrderInstance>? orders)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (string.IsNullOrWhiteSpace(skillInstanceId)
            || !_skillInventories[seatIndex].TryGet(new SkillInstanceId(skillInstanceId), out var instance))
        {
            return Reject(PreparationRejectCode.SkillNotFound);
        }

        if (orders is null)
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        var normalized = new List<SkillOrderInstance>(orders.Count);
        var orderIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in orders)
        {
            if (order is null || !TryValidateOrder(order, out var clean) || !orderIds.Add(clean.Id))
            {
                return Reject(PreparationRejectCode.InvalidLoadout);
            }
            normalized.Add(clean);
        }

        _skillInventories[seatIndex] = _skillInventories[seatIndex].Replace(instance.WithOrders(normalized));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 从所属角色技能库中移除一个具体技能个体。若该个体已安装，
    /// 只拆除该实例的槽位引用；同模板的其他技能个体及其订单不受影响。
    /// </summary>
    public PreparationCommandResult RemoveSkillInstance(PlayerSide seat, long expectedRevision, string skillInstanceId)
        => RemoveSkillInstance(seat, expectedRevision, "seat-inventory", skillInstanceId);

    public PreparationCommandResult RemoveSkillInstance(
        PlayerSide seat,
        long expectedRevision,
        string characterInstanceId,
        string skillInstanceId)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
            return Reject(reject);

        var seatIndex = SeatIndex(seat);
        if (string.IsNullOrWhiteSpace(characterInstanceId)
            || string.IsNullOrWhiteSpace(skillInstanceId)
            || !_skillInventories[seatIndex].Contains(new SkillInstanceId(skillInstanceId)))
        {
            return Reject(PreparationRejectCode.SkillNotFound);
        }

        foreach (var pair in _compositions[seatIndex].ToArray())
        {
            _compositions[seatIndex][pair.Key] = pair.Value with
            {
                CharacterSkillInstanceIds = pair.Value.CharacterSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
                CurrentWeaponSkillInstanceIds = pair.Value.CurrentWeaponSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
                ReserveWeaponSkillInstanceIds = pair.Value.ReserveWeaponSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
            };
        }

        _skillInventories[seatIndex] = _skillInventories[seatIndex].Remove(new SkillInstanceId(skillInstanceId));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 在两个角色技能库之间移动一个既有技能个体。其 SkillInstanceId 和内部
    /// 订单保持不变；只改变所属技能库。若该实例安装在
    /// 来源角色上，则在移交过程中一并拆除该安装关系。
    /// </summary>
    public PreparationCommandResult TransferSkillInstance(
        PlayerSide seat,
        long expectedRevision,
        string sourceCharacterInstanceId,
        string targetCharacterInstanceId,
        string skillInstanceId)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
            return Reject(reject);
        return Reject(PreparationRejectCode.SkillNotFound);
    }

    /// <summary>将已保存的阵容角色分配到独立的战场位置。</summary>
    public PreparationCommandResult SetPosition(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        int cell)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex][slotIndex] is null)
        {
            return Reject(PreparationRejectCode.InvalidSlot);
        }

        if (!_battlefield.IsHomeCell(BattlefieldCompiler.ToFieldSide(seat), cell))
        {
            return Reject(PreparationRejectCode.CellOutOfRange);
        }

        if (_positions[seatIndex][slotIndex] == cell)
        {
            return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
        }

        var otherSlot = Array.FindIndex(_positions[seatIndex], position => position == cell);
        var previousCell = _positions[seatIndex][slotIndex];
        if (otherSlot >= 0)
        {
            if (previousCell is null)
            {
                return Reject(PreparationRejectCode.CellOccupied);
            }

            _positions[seatIndex][otherSlot] = previousCell;
        }

        _positions[seatIndex][slotIndex] = cell;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult ClearSlot(PlayerSide seat, long expectedRevision, int slotIndex)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex][slotIndex] is { } characterInstanceId)
        {
            _compositions[seatIndex].Remove(characterInstanceId);
        }

        _deployments[seatIndex][slotIndex] = null;
        _positions[seatIndex][slotIndex] = null;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult Lock(PlayerSide seat, long expectedRevision)
    {
        if (IsConsumed)
        {
            return Reject(PreparationRejectCode.AlreadyConsumed);
        }

        if (IsRevealed)
        {
            return Reject(PreparationRejectCode.RosterLocked);
        }

        if (seat != ActingSeat)
        {
            return Reject(PreparationRejectCode.NotCurrentSeat);
        }

        if (expectedRevision != _revision)
        {
            return Reject(PreparationRejectCode.StaleRevision);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex].All(id => id is null))
        {
            return Reject(PreparationRejectCode.IncompleteRoster);
        }

        if (Enumerable.Range(0, _seatCapacity[seatIndex])
            .Any(index => _deployments[seatIndex][index] is not null && _positions[seatIndex][index] is null))
        {
            return Reject(PreparationRejectCode.PositionUnassigned);
        }

        _locked[seatIndex] = true;
        _revision++;
        _node = _protocol.Next(_node, seat == PlayerSide.Player0
            ? PreparationTrigger.LockPlayer0
            : PreparationTrigger.LockPlayer1);
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 将已揭示的准备配置一次性编译为真实且尚未开始的 AuthoritySession。
    /// 每个已安装技能个体中处于启用状态的订单个体，都会转化为
    /// 所属角色资源域中的订单模块。
    /// </summary>
    public PreparationCompileResult Compile()
    {
        if (IsConsumed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.AlreadyConsumed, null);
        }

        if (!IsRevealed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.NotReady, null);
        }

        AuthoritySession? session = null;
        try
        {
            var units = new List<AuthorityUnitSetup>(_seatCapacity[0] + _seatCapacity[1]);
            for (var seatIndex = 0; seatIndex < 2; seatIndex++)
            {
                var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
                for (var slotIndex = 0; slotIndex < _seatCapacity[seatIndex]; slotIndex++)
                {
                    if (_deployments[seatIndex][slotIndex] is not { } characterInstanceId)
                    {
                        continue;
                    }

                    var selection = _compositions[seatIndex][characterInstanceId];
                    var characterIndividualId = selection.CharacterInstanceId
                        ?? throw new InvalidOperationException("A deployed character composition is missing its persistent individual identity.");
                    var role = _roles[selection.RoleId];
                    var characterProfile = _characterProfiles[seatIndex].GetValueOrDefault(characterIndividualId);
                    var effectiveRole = characterProfile?.ApplyTo(role) ?? role;
                    var initialJarStocks = characterProfile?.ResourceWorld?.JarStocks ?? [];
                    var unitId = _seatUnitOffset[seatIndex] + slotIndex + 1;
                    var domainId = new CharacterDomainId(unitId);
                    var equippedArmors = new List<ArmorEquipment>();
                    if (selection.ArmorInstanceIds.Count > 0)
                    {
                        foreach (var armorInstanceId in selection.ArmorInstanceIds)
                        {
                            if (!_armorProfiles[seatIndex].TryGetValue(armorInstanceId, out var armorProfile))
                                throw new InvalidOperationException($"Armor instance '{armorInstanceId}' is missing from the seat inventory.");
                            var instance = new ArmorInstance(
                                new ArmorInstanceId(armorInstanceId),
                                armorProfile.Definition,
                                armorProfile.Profile);
                            equippedArmors.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equippedArmors.Count + 1), instance));
                        }
                    }
                    else
                    {
                        foreach (var armorId in selection.ArmorIds)
                        {
                            var armor = _armors[armorId];
                            var instance = new ArmorInstance(
                                new ArmorInstanceId($"character:{selection.CharacterInstanceId}/armor:{armorId}"),
                                armor);
                            equippedArmors.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equippedArmors.Count + 1), instance));
                        }
                    }

                    var currentWeapon = selection.CurrentWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.CurrentWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:current:{selection.CurrentWeaponId}"),
                            _weapons[selection.CurrentWeaponId],
                            1,
                            FindWeaponProfile(seatIndex, selection.CurrentWeaponInstanceId));
                    var reserveWeapon = selection.ReserveWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.ReserveWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:reserve:{selection.ReserveWeaponId}"),
                            _weapons[selection.ReserveWeaponId],
                            2,
                            FindWeaponProfile(seatIndex, selection.ReserveWeaponInstanceId));

                    units.Add(new AuthorityUnitSetup
                    {
                        UnitId = unitId,
                        Side = side,
                        Cell = _positions[seatIndex][slotIndex]
                            ?? throw new InvalidOperationException("A compiled character has no battlefield position."),
                        RoleInstanceId = new CharacterInstanceId($"character:{selection.CharacterInstanceId}"),
                        Weapons = WeaponComposition.Of(currentWeapon, reserveWeapon),
                        CharacterSkillInstanceIds = selection.CharacterSkillInstanceIds,
                        CurrentWeaponSkillInstanceIds = selection.CurrentWeaponSkillInstanceIds,
                        ReserveWeaponSkillInstanceIds = selection.ReserveWeaponSkillInstanceIds,
                        EquippedArmors = equippedArmors,
                        Role = effectiveRole,
                        Domain = effectiveRole.World is null
                            ? null
                            : CharacterDomainSetup.ForRole(
                                domainId,
                                effectiveRole,
                                _content.Shapes,
                                resourceAcceptedLiquids: initialJarStocks
                                    .Where(stock => stock.Liquid is LiquidKind.Yin or LiquidKind.Yang)
                                    .Select(stock => stock.Liquid)
                                    .Append(effectiveRole.World.Liquid)
                                    .Distinct()
                                    .ToArray(),
                                initialJars: initialJarStocks
                                    .SelectMany(stock => Enumerable.Repeat(
                                        new CharacterInitialJar(new ShapeId(stock.ShapeId), stock.Liquid),
                                        stock.Count))
                                    .ToArray()),
                    });
                }
            }

            var setup = new AuthoritySetup
            {
                Seed = Seed,
                Units = units,
                Battlefield = _battlefield,
                PhaseGraph = _phaseGraph,
                Tempo = _tempo,
                Visibility = _visibility,
                RuleSet = _ruleSet,
                OrderSchedulerBudget = _content.Ruleset.OrderSchedulerBudget,
                Skills = _skills,
                SkillInventory = new SkillLibrary(_skillInventories
                    .SelectMany(inventory => inventory.Instances)
                    .OrderBy(instance => instance.Id.Value, StringComparer.Ordinal)),
            };
            session = AuthoritySession.Create(setup);
            foreach (var unit in units)
            {
                var selection = FindSelection(unit.Side, unit.UnitId, out var seatIndex);
                var characterIndividualId = selection.CharacterInstanceId
                    ?? throw new InvalidOperationException("A deployed character composition is missing its persistent individual identity.");
                var role = _roles[selection.RoleId];
                _characterProfiles[seatIndex].TryGetValue(characterIndividualId, out var characterProfile);
                var effectiveRole = characterProfile is not null ? characterProfile.ApplyTo(role) : role;
                // 资源模块是独立配置个体。没有
                // 资源域的角色仍可拥有并持久化这些配置，但运行时不存在
                // 可供安装的资源域。应保留库存中的配置，
                // 只省略当前不可用的运行时投影，不应因此使整场对局编译失败。
                if (effectiveRole.World is not null)
                {
                    foreach (var item in selection.Producers
                        .OrderBy(p => p.Definition.DefinitionId, StringComparer.Ordinal)
                        .ThenBy(p => p.Key, StringComparer.Ordinal))
                    {
                        var producer = session.CreateProducer(unit.UnitId, item.Definition);
                        RequireInstall(session.InstallModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer");
                        if (!item.Enabled)
                        {
                            RequireInstall(session.DisableModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer disable");
                        }
                    }
                    foreach (var item in selection.Workbenches
                        .OrderBy(w => w.Definition.Slot)
                        .ThenBy(w => w.Definition.DefinitionId, StringComparer.Ordinal)
                        .ThenBy(w => w.Key, StringComparer.Ordinal))
                    {
                        var workbench = session.CreateWorkbench(unit.UnitId, item.Definition);
                        RequireInstall(session.InstallModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench");
                        if (!item.Enabled)
                        {
                            RequireInstall(session.DisableModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench disable");
                        }
                    }
                }

                var inventory = GetOrCreateSkillLibrary(seatIndex, characterIndividualId);
                // 未启用资源系统的角色没有可承载订单模块的资源域；其
                // 技能仍保留已配置订单，但不会生成依赖订单资源域的行动。
                if (effectiveRole.World is not null)
                {
                    foreach (var skillInstanceId in selection.AllSkillIds
                        .Distinct()
                        .OrderBy(id => id.Value, StringComparer.Ordinal))
                    {
                        if (!inventory.TryGet(skillInstanceId, out var skillInstance))
                        {
                            throw new InvalidOperationException($"Installed skill instance '{skillInstanceId}' is missing from its owning character's skill library.");
                        }

                        foreach (var order in skillInstance.Orders.OrderBy(item => item.Id, StringComparer.Ordinal))
                        {
                            var orderModule = session.CreateOrder(
                                unit.UnitId,
                                new OrderModuleDefinition(
                                    AuthoritySkillCatalog.OrderModuleKey(skillInstance.Id, order.Id),
                                    OrderType.A,
                                    order.Requirements));
                            RequireInstall(session.InstallModule(unit.UnitId, orderModule.Id.Value), unit.UnitId, "order");
                            if (!order.Enabled)
                            {
                                RequireInstall(session.DisableModule(unit.UnitId, orderModule.Id.Value), unit.UnitId, "order disable");
                            }
                        }
                    }
                }
            }

            session.BindController(PlayerSide.Player0, new LocalHumanController("local-human-p0"));
            session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
            _node = _protocol.Next(_node, PreparationTrigger.Compile);
            _revision++;
            return new PreparationCompileResult(true, PreparationRejectCode.None, session);
        }
        catch
        {
            session?.Dispose();
            throw;
        }
    }

    private bool CanMutate(PlayerSide seat, long expectedRevision, int slotIndex, out PreparationRejectCode reject)
    {
        reject = PreparationRejectCode.None;
        if (IsConsumed)
        {
            reject = PreparationRejectCode.AlreadyConsumed;
            return false;
        }

        if (IsRevealed)
        {
            reject = PreparationRejectCode.RosterLocked;
            return false;
        }

        if (seat != ActingSeat)
        {
            reject = PreparationRejectCode.NotCurrentSeat;
            return false;
        }

        if (expectedRevision != _revision)
        {
            reject = PreparationRejectCode.StaleRevision;
            return false;
        }

        if (slotIndex < 0 || slotIndex >= _seatCapacity[SeatIndex(seat)])
        {
            reject = PreparationRejectCode.InvalidSlot;
            return false;
        }

        return true;
    }

    private PreparationCommandResult Reject(PreparationRejectCode code)
        => new(false, code, _revision);

    private PlayerSide ActingSeat => DraftingSeat
        ?? throw new InvalidOperationException($"Preparation protocol '{_protocol.Id}' has no drafting seat at node '{_node}'.");

    private static int SeatIndex(PlayerSide seat) => seat == PlayerSide.Player0 ? 0 : 1;

    private WeaponDefinition? FindWeapon(string? weaponId, out PreparationRejectCode? reject)
    {
        reject = null;
        if (string.IsNullOrWhiteSpace(weaponId))
            return null;
        if (_weapons.TryGetValue(weaponId, out var weapon))
            return weapon;
        reject = PreparationRejectCode.UnknownWeapon;
        return null;
    }

    private Composition FindSelection(PlayerSide side, int unitId, out int seatIndex)
    {
        seatIndex = SeatIndex(side);
        var slotIndex = unitId - _seatUnitOffset[seatIndex] - 1;
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex]
            || _deployments[seatIndex][slotIndex] is not { } characterInstanceId
            || !_compositions[seatIndex].TryGetValue(characterInstanceId, out var composition))
        {
            throw new InvalidOperationException($"Compiled unit {unitId} has no deployed character composition.");
        }

        return composition;
    }

    private SkillLibrary GetOrCreateSkillLibrary(int seatIndex, string characterInstanceId)
        => _skillInventories[seatIndex];

    private PreparationEffectiveAttributesView BuildEffectiveAttributesView(int seatIndex, Composition selection)
    {
        var characterId = selection.CharacterInstanceId
            ?? throw new InvalidOperationException("A preparation composition is missing its character individual id.");
        var role = _roles[selection.RoleId];
        var characterProfile = _characterProfiles[seatIndex].TryGetValue(characterId, out var registeredCharacterProfile)
            ? registeredCharacterProfile
            : CharacterInstanceProfile.FromDefinition(role);
        var effectiveRole = characterProfile.ApplyTo(role);

        PreparationWeaponAttributeSourceView? currentWeaponView = null;
        var weaponProfileSources = new List<PreparationWeaponProfileSourceView>();
        var weaponTickModifier = 0;
        if (selection.CurrentWeaponId is { } weaponDefinitionId
            && _weapons.TryGetValue(weaponDefinitionId, out var weaponDefinition))
        {
            var weaponInstanceId = selection.CurrentWeaponInstanceId ?? $"weapon:preview:{characterId}:current";
            var weaponProfile = FindWeaponProfile(seatIndex, selection.CurrentWeaponInstanceId)
                ?? WeaponInstanceProfile.FromDefinition(weaponDefinition);
            var effectiveWeapon = weaponProfile.ApplyTo(weaponDefinition);
            weaponProfileSources.Add(new PreparationWeaponProfileSourceView(
                "当前武器", weaponInstanceId, true, weaponDefinition, weaponProfile, effectiveWeapon));
            weaponTickModifier = effectiveWeapon.TickModifier;
            currentWeaponView = new PreparationWeaponAttributeSourceView(
                weaponInstanceId,
                effectiveWeapon.Name,
                effectiveWeapon.TickModifier,
                effectiveWeapon.HitCount,
                effectiveWeapon.Range,
                effectiveWeapon.TargetMode,
                effectiveWeapon.AttackKind);
        }

        if (selection.ReserveWeaponId is { } reserveWeaponDefinitionId
            && _weapons.TryGetValue(reserveWeaponDefinitionId, out var reserveWeaponDefinition))
        {
            var reserveWeaponInstanceId = selection.ReserveWeaponInstanceId ?? $"weapon:preview:{characterId}:reserve";
            var reserveWeaponProfile = FindWeaponProfile(seatIndex, selection.ReserveWeaponInstanceId)
                ?? WeaponInstanceProfile.FromDefinition(reserveWeaponDefinition);
            weaponProfileSources.Add(new PreparationWeaponProfileSourceView(
                "备用武器", reserveWeaponInstanceId, false, reserveWeaponDefinition, reserveWeaponProfile,
                reserveWeaponProfile.ApplyTo(reserveWeaponDefinition)));
        }

        var equipped = new List<ArmorEquipment>();
        var armorSources = new List<PreparationArmorAttributeSourceView>();
        var armorProfileSources = new List<PreparationArmorProfileSourceView>();
        if (selection.ArmorInstanceIds.Count > 0)
        {
            foreach (var armorInstanceId in selection.ArmorInstanceIds)
            {
                if (!_armorProfiles[seatIndex].TryGetValue(armorInstanceId, out var registration))
                    throw new InvalidOperationException($"Armor instance '{armorInstanceId}' is missing from the seat inventory while building its preview.");
                var instance = new ArmorInstance(new ArmorInstanceId(armorInstanceId), registration.Definition, registration.Profile);
                equipped.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equipped.Count + 1), instance));
                armorProfileSources.Add(new PreparationArmorProfileSourceView(
                    armorInstanceId, registration.Definition, registration.Profile, registration.Profile));
                armorSources.Add(new PreparationArmorAttributeSourceView(
                    armorInstanceId,
                    registration.Profile.Name,
                    registration.Profile.PhysicalArmor,
                    registration.Profile.MagicArmor));
            }
        }
        else
        {
            foreach (var armorId in selection.ArmorIds)
            {
                if (!_armors.TryGetValue(armorId, out var definition))
                    continue;
                var instanceId = $"character:{characterId}/armor:{armorId}";
                var instance = new ArmorInstance(new ArmorInstanceId(instanceId), definition);
                equipped.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equipped.Count + 1), instance));
                armorProfileSources.Add(new PreparationArmorProfileSourceView(
                    instanceId, definition, instance.Profile, instance.Profile));
                armorSources.Add(new PreparationArmorAttributeSourceView(
                    instanceId, instance.Profile.Name, instance.Profile.PhysicalArmor, instance.Profile.MagicArmor));
            }
        }

        var defense = ArmorComposition.Evaluate(equipped);
        var channelSources = DamageChannelRules.All.Select(channel =>
        {
            var sources = equipped
                .Where(item => item.Armor.Profile.ChannelResistances?.Any(entry =>
                    entry.Channel == channel && entry.BonusBasisPoints != 0) == true)
                .Select(item => item.Armor.Id.Value)
                .ToArray();
            return new PreparationChannelResistanceView(
                channel,
                defense.ChannelResistanceBasisPoints[(int)channel],
                sources);
        }).ToArray();

        var resourceWorld = effectiveRole.World;
        var resourceJarStocks = characterProfile.ResourceWorld?.JarStocks?
            .Select(stock => new PreparationResourceJarStockView(stock.ShapeId, stock.Liquid.ToString(), stock.Count))
            .ToArray() ?? [];
        var installedSkills = selection.CharacterSkillInstanceIds
            .Concat(selection.CurrentWeaponSkillInstanceIds)
            .Concat(selection.ReserveWeaponSkillInstanceIds)
            .Select(id => id.Value)
            .ToArray();
        var skillViews = BuildSkillInstanceViews(GetOrCreateSkillLibrary(seatIndex, characterId))
            .ToDictionary(skill => skill.InstanceId, StringComparer.Ordinal);
        var installedSkillSources = new List<PreparationInstalledSkillSourceView>();
        AddInstalledSkillSources("角色技能槽", selection.CharacterSkillInstanceIds);
        AddInstalledSkillSources("当前武器技能槽", selection.CurrentWeaponSkillInstanceIds);
        AddInstalledSkillSources("备用武器技能槽", selection.ReserveWeaponSkillInstanceIds);

        void AddInstalledSkillSources(string slot, IReadOnlyList<SkillInstanceId> ids)
        {
            foreach (var id in ids)
            {
                if (!skillViews.TryGetValue(id.Value, out var skillView))
                    throw new InvalidOperationException($"Installed skill instance '{id.Value}' is missing from the seat inventory.");
                installedSkillSources.Add(new PreparationInstalledSkillSourceView(slot, skillView));
            }
        }

        return new PreparationEffectiveAttributesView(
            characterId,
            effectiveRole.MaxHp,
            effectiveRole.BaseTick,
            weaponTickModifier,
            checked(effectiveRole.BaseTick + weaponTickModifier),
            effectiveRole.PhysicalAttack,
            effectiveRole.MagicAttack,
            resourceWorld?.Shape.Value,
            resourceWorld?.Liquid.ToString(),
            resourceWorld?.ResourceZoneInitialCapacity,
            currentWeaponView,
            defense.PhysicalArmor,
            defense.MagicArmor,
            armorSources,
            channelSources,
            installedSkills,
            resourceJarStocks,
            role,
            characterProfile,
            weaponProfileSources,
            armorProfileSources,
            installedSkillSources);
    }

    private IReadOnlyList<PreparationSkillInstanceView> BuildSkillInstanceViews(SkillLibrary library)
    {
        return library.Instances
            .Select(instance =>
            {
                var definition = _skills[instance.DefinitionId];
                var orders = instance.Orders
                    .Select(order =>
                    {
                        var total = order.TotalJars;
                        var tier = SkillPowerTierResolver.ResolveForResourceDemand(definition, total);
                        return new PreparationSkillOrderView(
                            order.Id,
                            order.Requirements,
                            order.Enabled,
                            total,
                            tier?.Level ?? 0,
                            tier);
                    })
                    .ToArray();
                return new PreparationSkillInstanceView(
                    instance.Id.Value,
                    instance.DefinitionId,
                    definition.Name,
                    instance.Kind,
                    definition,
                    orders);
            })
            .ToArray();
    }

    private bool TryValidateOrder(SkillOrderInstance order, out SkillOrderInstance normalized)
    {
        normalized = order;
        if (string.IsNullOrWhiteSpace(order.Id)
            || order.Requirements is null
            || order.Requirements.Count == 0
            || order.Requirements.Count > MaxOrderRequirements)
        {
            return false;
        }

        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        var normalizedRequirements = new List<OrderRequirement>(order.Requirements.Count);
        long totalJars = 0;
        foreach (var requirement in order.Requirements)
        {
            if (requirement is null
                || requirement.Count <= 0
                || !_content.Shapes.Contains(requirement.Shape)
                || !LiquidSemantics.IsValidJarLiquid(requirement.Liquid)
                || !seen.Add((requirement.Shape, requirement.Liquid)))
            {
                return false;
            }

            totalJars += requirement.Count;
            normalizedRequirements.Add(requirement);
        }

        if (totalJars > MaxOrderTotalJars)
        {
            return false;
        }

        normalized = new SkillOrderInstance(order.Id, Array.AsReadOnly(normalizedRequirements.ToArray()), order.Enabled);
        return true;
    }

    private bool TryResolveSkillAssignments(
        int seatIndex,
        string characterInstanceId,
        RoleCoreDefinition role,
        WeaponDefinition? currentWeapon,
        WeaponDefinition? reserveWeapon,
        PreparationSlotSelection selection,
        out IReadOnlyList<SkillInstanceId> characterSkillIds,
        out IReadOnlyList<SkillInstanceId> currentWeaponSkillIds,
        out IReadOnlyList<SkillInstanceId> reserveWeaponSkillIds,
        out PreparationRejectCode reject)
    {
        characterSkillIds = [];
        currentWeaponSkillIds = [];
        reserveWeaponSkillIds = [];
        reject = PreparationRejectCode.None;
        var inventory = GetOrCreateSkillLibrary(seatIndex, characterInstanceId);

        var chosenCharacter = selection.CharacterSkillInstanceIds ?? [];
        var chosenCurrent = selection.CurrentWeaponSkillInstanceIds ?? [];
        var chosenReserve = selection.ReserveWeaponSkillInstanceIds ?? [];

        if (chosenCharacter.Count > role.SkillSlotCapacity
            || chosenCurrent.Count > (currentWeapon?.SkillSlotCapacity ?? 0)
            || chosenReserve.Count > (reserveWeapon?.SkillSlotCapacity ?? 0))
        {
            reject = PreparationRejectCode.SkillSlotCapacityExceeded;
            return false;
        }

        var assigned = new HashSet<string>(StringComparer.Ordinal);
        if (!Resolve(chosenCharacter, SkillKind.Character, out characterSkillIds, out reject)
            || !Resolve(chosenCurrent, SkillKind.Weapon, out currentWeaponSkillIds, out reject)
            || !Resolve(chosenReserve, SkillKind.Weapon, out reserveWeaponSkillIds, out reject))
        {
            return false;
        }

        return true;

        bool Resolve(
            IReadOnlyList<string> selectedIds,
            SkillKind expectedKind,
            out IReadOnlyList<SkillInstanceId> resolved,
            out PreparationRejectCode localReject)
        {
            localReject = PreparationRejectCode.None;
            var values = new List<SkillInstanceId>(selectedIds.Count);
            foreach (var selectedId in selectedIds)
            {
                if (string.IsNullOrWhiteSpace(selectedId)
                    || !inventory.TryGet(new SkillInstanceId(selectedId), out var instance))
                {
                    localReject = PreparationRejectCode.SkillNotFound;
                    resolved = [];
                    return false;
                }

                if (instance.Kind != expectedKind)
                {
                    localReject = PreparationRejectCode.SkillKindMismatch;
                    resolved = [];
                    return false;
                }

                if (!assigned.Add(selectedId))
                {
                    localReject = PreparationRejectCode.SkillAlreadyInstalled;
                    resolved = [];
                    return false;
                }

                values.Add(instance.Id);
            }

            resolved = Array.AsReadOnly(values.ToArray());
            return true;
        }

    }

    private bool TryResolveLoadout(
        RoleCoreDefinition role,
        PreparationSlotSelection selection,
        out IReadOnlyList<PreparationProducerSelection> producers,
        out IReadOnlyList<PreparationWorkbenchSelection> workbenches)
    {
        producers = [];
        workbenches = [];

        // 角色默认值仅用于创建新配置时提供便利，不构成所有权或兼容性
        // 规则。没有资源世界模板的角色仍可持有已配置的模块
        // 个体；这些模块能否运行由资源运行时决定。
        var world = role.World;
        var defaults = role.Defaults;
        var defaultProducers = new List<ProducerModuleDefinition>();
        if (defaults is null)
        {
            if (world?.Producer is { } roleProducer)
                defaultProducers.Add(roleProducer);
        }
        else
        {
            foreach (var producerId in defaults.ProducerIds)
            {
                var found = _content.ProducerLibrary.FirstOrDefault(p => p.DefinitionId == producerId)
                    ?? (world?.Producer?.DefinitionId == producerId ? world.Producer : null);
                if (found is null)
                    return false;
                defaultProducers.Add(found);
            }
        }

        var defaultWorkbench = (defaults is not null && !string.IsNullOrWhiteSpace(defaults.WorkbenchId)
                ? _content.WorkbenchLibrary.FirstOrDefault(w => w.DefinitionId == defaults.WorkbenchId)
                : null)
            ?? world?.Workbench;

        var chosenProducers = selection.Producers
            ?? defaultProducers.Select((producer, index) => new PreparationProducerSelection($"p{index + 1}", producer, true)).ToArray();
        var chosenWorkbenches = selection.Workbenches
            ?? (defaultWorkbench is null
                ? Array.Empty<PreparationWorkbenchSelection>()
                : [new PreparationWorkbenchSelection("w1", defaultWorkbench, true)]);

        var producerKeys = new HashSet<string>(StringComparer.Ordinal);
        var resolvedProducers = new List<PreparationProducerSelection>(chosenProducers.Count);
        foreach (var item in chosenProducers)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !producerKeys.Add(item.Key))
            {
                return false;
            }

            var definition = item.Definition;
            if (!IsValidProducerConfiguration(definition))
                return false;

            resolvedProducers.Add(item);
        }

        var workbenchKeys = new HashSet<string>(StringComparer.Ordinal);
        var slots = new HashSet<WorkbenchSlot>();
        var resolvedWorkbenches = new List<PreparationWorkbenchSelection>(chosenWorkbenches.Count);
        foreach (var item in chosenWorkbenches)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !workbenchKeys.Add(item.Key))
            {
                return false;
            }

            var definition = item.Definition;
            if (!IsValidWorkbenchConfiguration(definition)
                || !slots.Add(definition.Slot))
            {
                return false;
            }

            // 保留工作台自身的形状/液性策略，不要根据
            // 角色模板重写该策略；不匹配属于运行时可行性结果，不是保存错误。
            resolvedWorkbenches.Add(item);
        }

        producers = resolvedProducers;
        workbenches = resolvedWorkbenches;
        return true;
    }

    private bool IsValidProducerConfiguration(ProducerModuleDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.DefinitionId)
            || definition.IntervalTicks <= 0
            || definition.AmountPerCycle < 0
            || definition.BufferCapacity < 0
            || !Enum.IsDefined(definition.OutputKind))
        {
            return false;
        }

        if (definition.OutputKind == ProducerOutputKind.EmptyJar)
            return definition.Liquid == LiquidKind.Empty
                && definition.Shape is { } emptyJarShape
                && _content.Shapes.Contains(emptyJarShape);

        if (!LiquidSemantics.IsRoleLiquid(definition.Liquid))
            return false;

        if (definition.OutputKind == ProducerOutputKind.Jar)
            return definition.Shape is { } jarShape && _content.Shapes.Contains(jarShape);

        return definition.OutputKind == ProducerOutputKind.Liquid && definition.Shape is null;
    }

    private bool IsValidWorkbenchConfiguration(WorkbenchModuleDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.DefinitionId)
            || definition.JarCapacity < 0
            || definition.LiquidCapacity < 0
            || definition.StoredLiquidCount < 0
            || definition.StoredLiquidCount > definition.LiquidCapacity
            || !Enum.IsDefined(definition.Slot)
            || !Enum.IsDefined(definition.StoredLiquidType)
            || definition.MainShapes is null
            || definition.ExtraShapes is null
            || definition.AcceptedLiquids is null)
        {
            return false;
        }

        // 空能力集合，以及工作台不接受的已存储液性，都是合法的
        // 玩家配置。它们可能导致工作台在运行时不可用，但不属于
        // 结构损坏，不得阻止装配配置保存。
        var seenShapes = new HashSet<ShapeId>();
        foreach (var shape in definition.MainShapes.Concat(definition.ExtraShapes))
        {
            if (!_content.Shapes.Contains(shape) || !seenShapes.Add(shape))
                return false;
        }

        var seenLiquids = new HashSet<LiquidKind>();
        foreach (var liquid in definition.AcceptedLiquids)
        {
            if (!LiquidSemantics.IsRoleLiquid(liquid) || !seenLiquids.Add(liquid))
                return false;
        }

        return true;
    }

    private static void RequireInstall(AuthorityChangeResult result, int unitId, string kind)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Could not install {kind} for unit {unitId}: {result.RejectCode}");
        }
    }


    private WeaponInstanceProfile? FindWeaponProfile(int seatIndex, string? weaponInstanceId)
        => weaponInstanceId is not null
            && _weaponProfiles[seatIndex].TryGetValue(weaponInstanceId, out var profile)
                ? profile
                : null;

    private IReadOnlyList<PreparationRevealedSlotView> BuildRevealedSlots()
    {
        var slots = new List<PreparationRevealedSlotView>(_seatCapacity[0] + _seatCapacity[1]);
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
            for (var slotIndex = 0; slotIndex < _seatCapacity[seatIndex]; slotIndex++)
            {
                if (_deployments[seatIndex][slotIndex] is not { } characterInstanceId)
                {
                    continue;
                }

                var selection = _compositions[seatIndex][characterInstanceId];
                slots.Add(new PreparationRevealedSlotView(
                    _seatUnitOffset[seatIndex] + slotIndex + 1,
                    slotIndex,
                    side,
                    _positions[seatIndex][slotIndex]
                        ?? throw new InvalidOperationException("A revealed character has no battlefield position."),
                    selection.RoleId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId ?? string.Empty,
                    selection.CurrentWeaponId is null ? string.Empty : _weapons[selection.CurrentWeaponId].Name,
                    selection.CharacterInstanceId));
            }
        }

        return slots;
    }
}
