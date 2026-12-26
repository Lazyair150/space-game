using System.Collections.Concurrent;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Serializes every authority/v3 call onto one dedicated thread. v3 sessions are thread-affine
/// (v3 docs 06: "会话创建线程是唯一读写线程"); the HTTP host therefore never touches v3 from
/// request threads. All host state stays on this loop; callers only enqueue work and wait.
/// </summary>
public sealed class LocalDuelLoop : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly HostContentRuntime _content;
    private readonly bool _fixtureMode;
    private readonly bool _hotSeat;
    private LocalDuelService? _service;
    private Exception? _startError;
    private bool _disposed;

    public LocalDuelLoop(HostContentRuntime content, bool fixtureMode = false, bool hotSeat = false)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _fixtureMode = fixtureMode;
        _hotSeat = hotSeat;
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "atbduel-local-session",
        };
        _thread.Start();
        _ready.Wait();
        if (_startError is not null)
        {
            throw new InvalidOperationException("Local host session could not start.", _startError);
        }
    }

    public HostStateDto GetState() => Invoke(service => service.GetState());

    public HostStateDto GetSpectatorState() => Invoke(service => service.GetSpectatorState());

    public HostStateDto Reset(ulong? seed) => Invoke(service => service.Reset(seed));

    public HostStateDto CreateCharacter(HostCharacterCreateRequest request) => Invoke(service => service.CreateCharacter(request));
    public HostStateDto UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
        => Invoke(service => service.UpdateCharacterProfile(request));
    public HostStateDto CreateWeaponInstance(HostWeaponInstanceCreateRequest request)
        => Invoke(service => service.CreateWeaponInstance(request));
    public HostStateDto DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request)
        => Invoke(service => service.DeleteWeaponInstance(request));
    public HostStateDto UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
        => Invoke(service => service.UpdateWeaponProfile(request));
    public HostStateDto CreateArmorInstance(HostArmorInstanceCreateRequest request)
        => Invoke(service => service.CreateArmorInstance(request));
    public HostStateDto UpdateArmorProfile(HostArmorProfileUpdateRequest request)
        => Invoke(service => service.UpdateArmorProfile(request));
    public HostStateDto DeleteArmorInstance(HostArmorInstanceDeleteRequest request)
        => Invoke(service => service.DeleteArmorInstance(request));

    public HostStateDto CreateSkillInstance(HostSkillInstanceCreateRequest request)
        => Invoke(service => service.CreateSkillInstance(request));

    public HostStateDto DeleteSkillInstance(HostSkillInstanceDeleteRequest request)
        => Invoke(service => service.DeleteSkillInstance(request));

    public HostStateDto TransferSkillInstance(HostSkillInstanceTransferRequest request)
        => Invoke(service => service.TransferSkillInstance(request));

    public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
        => Invoke(service => service.TransferCharacter(request));

    public HostStateDto Handoff() => Invoke(service => service.Handoff());

    public HostIntentResponse Submit(HostIntentRequest request) => Invoke(service => service.Submit(request));

    public HostDraftResponse ApplyDraft(HostDraftRequest request) => Invoke(service => service.ApplyDraft(request));

    public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
        => Invoke(service => service.ApplyPreparation(request));

    public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
        => Invoke(service => service.ApplyConcepts(request));

    public HostReplayExportDto ExportReadOnlyReplay()
        => Invoke(service => service.ExportReadOnlyReplay());

    public HostTranscriptDto ExportTranscript()
        => Invoke(service => service.ExportTranscript());

    public HostStateDto ImportTranscript(HostTranscriptDto transcript)
        => Invoke(service => service.ImportTranscript(transcript));

    private T Invoke<T>(Func<LocalDuelService, T> operation)
    {
        if (Thread.CurrentThread == _thread)
        {
            return operation(_service!);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                completion.SetResult(operation(_service!));
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        return completion.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        try
        {
            _service = new LocalDuelService(_content, _fixtureMode, _hotSeat);
        }
        catch (Exception exception)
        {
            _startError = exception;
            _ready.Set();
            return;
        }

        _ready.Set();
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            action();
        }

        _service.Dispose();
        _service = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();
        _thread.Join(3000);
        _queue.Dispose();
        _ready.Dispose();
    }
}
