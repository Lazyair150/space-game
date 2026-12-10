using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace FpsWorld;

/// <summary>
/// Anti-corruption boundary between the FPS host and V3 Runtime.
/// Owns the V3 session lifecycle, host-owned Workbench identities and commit cursor.
/// It never mirrors World stock or duplicates domain rules.
/// </summary>
internal sealed class FpsV3WorldAdapter : IDisposable
{
    private readonly Dictionary<V3WorkbenchId, WorkbenchPresetDefinition> _ownedWorkbenches = [];
    private long _lastCommitId;

    public V3WorldSession Session { get; private set; } = null!;
    public IReadOnlyDictionary<V3WorkbenchId, WorkbenchPresetDefinition> OwnedWorkbenches => _ownedWorkbenches;

    public void Reset()
    {
        _ownedWorkbenches.Clear();
        Session?.Dispose();

        var mainPreset = WorkbenchCatalog.Require("starter-main");
        var secondaryPreset = WorkbenchCatalog.Require("starter-secondary");
        Session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: mainPreset.ToDefinition(),
            SecondaryWorkbench: secondaryPreset.ToDefinition()));

        var initial = Session.CaptureSnapshot();
        Register(mainPreset, initial.Zones.Single(zone => zone.Zone == V3Zone.Main).WorkbenchId);
        Register(secondaryPreset, initial.Zones.Single(zone => zone.Zone == V3Zone.Secondary).WorkbenchId);
        foreach (var preset in WorkbenchCatalog.Presets)
        {
            if (preset.Id == mainPreset.Id || preset.Id == secondaryPreset.Id) continue;
            _ownedWorkbenches[Session.CreateWorkbench(preset.ToDefinition())] = preset;
        }
        _lastCommitId = 0;
    }

    public string InstanceOf(string presetId) =>
        _ownedWorkbenches.Single(pair => pair.Value.Id == presetId).Key.ToString();

    public bool TryFindWorkbenchInstance(string instanceId, out V3WorkbenchId workbenchId)
    {
        foreach (var candidate in _ownedWorkbenches.Keys)
        {
            if (string.Equals(candidate.ToString(), instanceId, StringComparison.OrdinalIgnoreCase))
            {
                workbenchId = candidate;
                return true;
            }
        }
        workbenchId = default;
        return false;
    }

    public IReadOnlyList<V3CommitRecord> DrainCommits(int maxCount = 256)
    {
        var commits = Session.GetCommits(_lastCommitId, maxCount);
        if (commits.Count > 0) _lastCommitId = commits[^1].CommitId;
        return commits;
    }

    public void Dispose()
    {
        Session?.Dispose();
        Session = null!;
        _ownedWorkbenches.Clear();
    }

    private void Register(WorkbenchPresetDefinition preset, V3WorkbenchId? id)
    {
        if (id is { } value) _ownedWorkbenches[value] = preset;
    }
}
