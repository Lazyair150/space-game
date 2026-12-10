namespace FpsWorld;

/// <summary>
/// Owns only the host-side lifetime of already-released skill effects.
/// It does not decide whether an order is feasible or delivered.
/// </summary>
internal sealed class SkillEffectRuntime
{
    private readonly List<ActiveSkillEffectDto> _activeEffects = [];
    private long _nextId;

    public IReadOnlyList<ActiveSkillEffectDto> Snapshot() => _activeEffects.ToArray();

    public void Reset()
    {
        _activeEffects.Clear();
        _nextId = 0;
    }

    public void Activate(SkillOrderSlot slot, long releaseEventId, string element)
    {
        var duration = slot.Definition.DurationTicks;
        _activeEffects.Add(new ActiveSkillEffectDto(
            ++_nextId,
            releaseEventId,
            slot.Id,
            duration,
            duration,
            slot.TargetX,
            slot.TargetY,
            slot.Radius,
            slot.Width,
            slot.Length,
            slot.Damage,
            slot.OriginX,
            slot.OriginY,
            element));
    }

    public IReadOnlyList<string> Advance()
    {
        List<string>? expired = null;
        for (var index = _activeEffects.Count - 1; index >= 0; index--)
        {
            var effect = _activeEffects[index];
            var remaining = effect.RemainingTicks - 1;
            if (remaining <= 0)
            {
                expired ??= [];
                expired.Add(effect.SkillId);
                _activeEffects.RemoveAt(index);
            }
            else
            {
                _activeEffects[index] = effect with { RemainingTicks = remaining };
            }
        }
        return expired ?? [];
    }
}
