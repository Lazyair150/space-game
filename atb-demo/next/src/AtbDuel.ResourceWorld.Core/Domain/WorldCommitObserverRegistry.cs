namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// World 提交观察模块：管理订阅、只读快照分发与观察错误诊断。
/// 观察者失败永远不会回滚或改变已经提交的 World 结果。
/// </summary>
internal sealed class WorldCommitObserverRegistry
{
    private const int ErrorLogLimit = 16;
    private IWorldCommitObserver[] _observers = [];
    private readonly List<string> _observerErrors = [];
    private readonly List<string> _snapshotErrors = [];
    private int _observerDepth;
    private int _observerErrorCount;
    private int _snapshotErrorCount;
    private int _skippedObserverCount;

    public bool IsNotifying => _observerDepth > 0;

    public IReadOnlyList<string> ObserverErrors => Array.AsReadOnly(_observerErrors.ToArray());
    public IReadOnlyList<string> SnapshotErrors => Array.AsReadOnly(_snapshotErrors.ToArray());

    public void EnterObserver() => _observerDepth++;

    public void ExitObserver()
    {
        if (_observerDepth > 0)
        {
            _observerDepth--;
        }
    }

    public IDisposable ObserveCommits(Action<WorldCommitRecord> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var adapter = new PublicCommitObserver(callback);
        Register(adapter);
        return new Subscription(this, adapter);
    }

    public void Register(IWorldCommitObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (Array.IndexOf(_observers, observer) >= 0)
        {
            return;
        }

        var next = new IWorldCommitObserver[_observers.Length + 1];
        Array.Copy(_observers, next, _observers.Length);
        next[^1] = observer;
        _observers = next;
    }

    public bool Unregister(IWorldCommitObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var index = Array.IndexOf(_observers, observer);
        if (index < 0)
        {
            return false;
        }

        var next = new IWorldCommitObserver[_observers.Length - 1];
        Array.Copy(_observers, 0, next, 0, index);
        Array.Copy(_observers, index + 1, next, index, _observers.Length - index - 1);
        _observers = next;
        return true;
    }

    public CommitObservationDiagnostics CreateDiagnostics() => new(
        _observerErrorCount,
        _snapshotErrorCount,
        _skippedObserverCount,
        Array.AsReadOnly(_observerErrors.ToArray()));

    public void NotifyCommitted(
        CommitInfo commit,
        Func<WorldResourceSnapshot> captureSnapshot)
    {
        var observers = _observers;
        if (observers.Length == 0)
        {
            return;
        }

        var wantsSnapshot = new bool[observers.Length];
        var skip = new bool[observers.Length];
        var anySnapshot = false;
        for (var index = 0; index < observers.Length; index++)
        {
            try
            {
                wantsSnapshot[index] = observers[index].WantsSnapshot;
                anySnapshot |= wantsSnapshot[index];
            }
            catch (Exception exception)
            {
                skip[index] = true;
                _skippedObserverCount++;
                _observerErrorCount++;
                AddBoundedError(_observerErrors, $"{observers[index].GetType().Name}：{exception.Message}");
            }
        }

        WorldResourceSnapshot? snapshot = null;
        var snapshotCaptureFailed = false;
        if (anySnapshot)
        {
            try
            {
                snapshot = captureSnapshot();
            }
            catch (Exception exception)
            {
                snapshotCaptureFailed = true;
                _snapshotErrorCount++;
                AddBoundedError(_snapshotErrors, $"快照捕获失败：{exception.Message}");
            }
        }

        if (snapshotCaptureFailed)
        {
            commit = commit with { SnapshotCaptureFailed = true };
        }

        // 诊断是独立对象：当前提交派发期间发生的异常会在下一次提交诊断中体现。
        commit = commit with { Diagnostics = CreateDiagnostics() };

        for (var index = 0; index < observers.Length; index++)
        {
            if (skip[index])
            {
                continue;
            }

            var observer = observers[index];
            EnterObserver();
            try
            {
                observer.OnCommitted(commit, wantsSnapshot[index] ? snapshot : null);
            }
            catch (Exception exception)
            {
                _observerErrorCount++;
                AddBoundedError(_observerErrors, $"{observer.GetType().Name}：{exception.Message}");
            }
            finally
            {
                ExitObserver();
            }
        }
    }

    private static void AddBoundedError(List<string> errors, string message)
    {
        errors.Add(message);
        if (errors.Count > ErrorLogLimit)
        {
            errors.RemoveAt(0);
        }
    }

    private sealed class PublicCommitObserver(Action<WorldCommitRecord> callback) : IWorldCommitObserver
    {
        public bool WantsSnapshot => true;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            var identity = commit.Identity
                ?? throw new InvalidOperationException("已提交的观察记录缺少提交身份。");
            var changedZones = Array.AsReadOnly(commit.ChangedZones
                .Select(zone => new WorldChangedZone(zone.ZoneIndex, zone.ZoneName, zone.ZoneVersion))
                .ToArray());
            var commitFacts = commit.Facts ?? Array.Empty<ICommitFact>();
            var facts = Array.AsReadOnly(commitFacts.Select(fact => fact.Kind).ToArray());
            var registrations = Array.AsReadOnly(commitFacts
                .OfType<MovementRegisteredFact>()
                .Select(fact => new WorldMovementRegistration(
                    fact.RegistrationId,
                    fact.Boundary.ToString(),
                    fact.Origin.ToString(),
                    fact.ExecutionId,
                    fact.Position,
                    fact.JarCount,
                    fact.LiquidType,
                    fact.LiquidCount))
                .ToArray());

            callback(new WorldCommitRecord(
                identity.IncarnationId.ToString(),
                identity.CommitId.Value,
                identity.LogicalActionId,
                commit.Kind.ToString(),
                commit.ExecutionId,
                commit.WorldVersion,
                changedZones,
                facts,
                commit.SnapshotCaptureFailed,
                snapshot,
                registrations));
        }
    }

    private sealed class Subscription(
        WorldCommitObserverRegistry registry,
        IWorldCommitObserver observer) : IDisposable
    {
        private WorldCommitObserverRegistry? _registry = registry;

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _registry, null);
            current?.Unregister(observer);
        }
    }
}
