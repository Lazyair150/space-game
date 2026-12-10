namespace FpsWorld;

/// <summary>
/// Owns the independent progression state for the FPS supply-line mission.
/// It does not issue V3 commands or mutate skill execution state.
/// </summary>
internal sealed class MissionProgress
{
    private const int KillsPerWave = 4;
    private const int MissionWaveCount = 3;
    private const int MissionKillGoal = KillsPerWave * MissionWaveCount;

    public int Kills { get; private set; }
    public int PulseDeliveries { get; private set; }
    public bool IsCompleted { get; private set; }
    public int UnlockedSkillSlots { get; private set; } = 2;
    public int PermanentSkillSlots { get; private set; } = 2;
    public bool OwnsBeamSkillStone { get; private set; }

    public void Reset()
    {
        Kills = 0;
        PulseDeliveries = 0;
        IsCompleted = false;
        UnlockedSkillSlots = PermanentSkillSlots;
    }

    public void RecordCombatKills(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        Kills = Math.Min(MissionKillGoal, Kills + count);
    }

    public void RecordPulseDelivery() =>
        PulseDeliveries = Math.Min(1, PulseDeliveries + 1);

    /// <summary>Returns true exactly once when all mission completion facts exist.</summary>
    public bool TryComplete()
    {
        if (IsCompleted || Kills < MissionKillGoal || PulseDeliveries < 1)
            return false;

        IsCompleted = true;
        PermanentSkillSlots = 3;
        OwnsBeamSkillStone = true;
        UnlockedSkillSlots = PermanentSkillSlots;
        return true;
    }

    public MissionStateDto ToSnapshot()
    {
        var wave = Math.Min(MissionWaveCount, Kills / KillsPerWave + 1);
        var waveKills = Kills >= MissionKillGoal ? KillsPerWave : Kills % KillsPerWave;
        return new MissionStateDto(
            "supply-line-trial",
            "补给线试炼",
            "清除三个阶段的敌人（共 12 个），并完成一次脉冲订单交付。",
            Kills,
            MissionKillGoal,
            PulseDeliveries,
            1,
            IsCompleted,
            UnlockedSkillSlots,
            "定向光束技能石",
            IsCompleted,
            wave,
            MissionWaveCount,
            waveKills,
            KillsPerWave);
    }
}
