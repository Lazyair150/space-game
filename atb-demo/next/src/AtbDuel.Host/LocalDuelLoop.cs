using System.Collections.Concurrent;
using AtbDuel.Contracts;
using AtbDuel.Characters;

namespace AtbDuel.Host;

/// <summary>
/// 将所有 Authority 与资源域会话调用串行调度到专用线程。
/// 资源域会话具有线程亲和性，因此 HTTP 请求线程不得直接访问会话对象。
/// Host 状态只在线程循环中读写；其他线程通过队列提交操作并等待结果。
/// </summary>
public sealed class LocalDuelLoop : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _lifecycleGate = new();
    private readonly HostContentRuntime _content;
    private readonly ICharacterDomainBackendFactory _backendFactory;
    private readonly bool _fixtureMode;
    private readonly bool _hotSeat;
    private LocalDuelService? _service;
    private Exception? _startError;
    private bool _disposed;

    public LocalDuelLoop(HostContentRuntime content, bool fixtureMode = false, bool hotSeat = false, ICharacterDomainBackendFactory? backendFactory = null)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _backendFactory = backendFactory ?? throw new ArgumentNullException(nameof(backendFactory));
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
            _thread.Join();
            _queue.Dispose();
            _ready.Dispose();
            throw new InvalidOperationException("Local host session could not start.", _startError);
        }
    }

    public HostStateDto GetState() => Invoke(service => service.GetState());

    public HostStateDto GetSpectatorState() => Invoke(service => service.GetSpectatorState());

    public HostStateDto Reset(ulong? seed) => Invoke(service => service.Reset(seed));

    public HostWriteResponse CreateCharacter(HostCharacterCreateRequest request) => Invoke(service => service.CreateCharacter(request));
    public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
        => Invoke(service => service.UpdateCharacterProfile(request));
    public HostWriteResponse CreateWeaponInstance(HostWeaponInstanceCreateRequest request)
        => Invoke(service => service.CreateWeaponInstance(request));
    public HostWriteResponse DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request)
        => Invoke(service => service.DeleteWeaponInstance(request));
    public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
        => Invoke(service => service.UpdateWeaponProfile(request));
    public HostWriteResponse CreateArmorInstance(HostArmorInstanceCreateRequest request)
        => Invoke(service => service.CreateArmorInstance(request));
    public HostWriteResponse UpdateArmorProfile(HostArmorProfileUpdateRequest request)
        => Invoke(service => service.UpdateArmorProfile(request));
    public HostWriteResponse DeleteArmorInstance(HostArmorInstanceDeleteRequest request)
        => Invoke(service => service.DeleteArmorInstance(request));

    public HostWriteResponse CreateSkillInstance(HostSkillInstanceCreateRequest request)
        => Invoke(service => service.CreateSkillInstance(request));

    public HostWriteResponse DeleteSkillInstance(HostSkillInstanceDeleteRequest request)
        => Invoke(service => service.DeleteSkillInstance(request));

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
        ArgumentNullException.ThrowIfNull(operation);

        if (Thread.CurrentThread == _thread)
        {
            lock (_lifecycleGate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            return operation(_service!);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
        }

        return completion.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        try
        {
            _service = new LocalDuelService(_content, _fixtureMode, _hotSeat, backendFactory: _backendFactory);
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
        if (Thread.CurrentThread == _thread)
        {
            throw new InvalidOperationException("The session loop cannot be disposed from its own thread.");
        }

        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.CompleteAdding();

            // 等待已入队操作全部完成，再释放队列与启动信号，避免后台线程仍在枚举队列时资源被提前释放。
            _thread.Join();
            _queue.Dispose();
            _ready.Dispose();
        }
    }
}
