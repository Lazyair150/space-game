namespace AtbDuel.Kernel;

/// <summary>
/// 配置快照冻结与有序复制的纯逻辑协作者：不持有对局状态，仅将调用方提供的
/// 武器/技能档案复制为只读快照，保证回放配置摘要与创建期快照一致（P1 拆分）。
/// </summary>
internal static class KernelProfileFreeze
{
    internal static Dictionary<string, SkillProfile> CopySkills(IReadOnlyDictionary<string, SkillProfile>? skills)
    {
        var copy = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        if (skills is null)
        {
            return copy;
        }

        foreach (var pair in skills.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (pair.Key is null || pair.Value is null)
            {
                throw new ArgumentException("Skill keys and profiles must not be null.", nameof(skills));
            }

            copy[pair.Key] = FreezeSkillProfile(pair.Value);
        }

        return copy;
    }

    internal static WeaponProfile FreezeWeaponProfile(WeaponProfile profile)
        => profile with
        {
            SkillIds = profile.SkillIds is null ? null : Array.AsReadOnly(profile.SkillIds.ToArray()),
            DamagePanel = profile.DamagePanel is null ? null : Array.AsReadOnly(profile.DamagePanel.ToArray()),
            SegmentMultipliersBasisPoints = profile.SegmentMultipliersBasisPoints is null
                ? null
                : Array.AsReadOnly(profile.SegmentMultipliersBasisPoints.ToArray()),
        };

    internal static SkillProfile FreezeSkillProfile(SkillProfile profile)
        => profile with
        {
            Effects = profile.Effects is null ? null : Array.AsReadOnly(profile.Effects.ToArray()),
            SegmentMultipliersBasisPoints = profile.SegmentMultipliersBasisPoints is null
                ? null
                : Array.AsReadOnly(profile.SegmentMultipliersBasisPoints.ToArray()),
        };
}
