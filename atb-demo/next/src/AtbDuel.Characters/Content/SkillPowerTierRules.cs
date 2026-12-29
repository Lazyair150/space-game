namespace AtbDuel.Characters;

/// <summary>
/// 技能等级表的唯一正式校验规则。内容包校验与运行时权威会话
/// 都收敛到此处；两个入口只传入不同上下文（路径前缀与错误呈现方式），
/// 不各自维护同一条玩法规则。
/// </summary>
public static class SkillPowerTierRules
{
    /// <summary>校验技能 Lv.1/2/3 完整表及每级玩法规则，返回稳定的错误码、路径与说明。</summary>
    public static IReadOnlyList<ContentError> Validate(SkillDefinition skill, string path = "skill")
    {
        ArgumentNullException.ThrowIfNull(skill);
        var errors = new List<ContentError>();
        var tiers = skill.PowerTiers;
        if (tiers is null || tiers.Count != 3)
        {
            errors.Add(new("skill.powerTiers.count", path + ".powerTiers", "A skill must define exactly three effect levels (Lv.1, Lv.2, Lv.3)."));
            return errors;
        }

        var levels = new HashSet<int>();
        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i];
            var tierPath = $"{path}.powerTiers[{i}]";
            if (tier is null)
            {
                errors.Add(new("skill.powerTier.missing", tierPath, "Skill power tier must not be null."));
                continue;
            }
            if (tier.Level is < 1 or > 3)
                errors.Add(new("skill.powerTier.level.invalid", tierPath + ".level", "Power tier level must be 1, 2 or 3."));
            else if (!levels.Add(tier.Level))
                errors.Add(new("skill.powerTier.level.duplicate", tierPath + ".level", "Power tier level must be unique within a skill."));
            if (tier.MinimumTotalJars <= 0) errors.Add(new("skill.powerTier.minimumCost.invalid", tierPath + ".minimumTotalJars", "Power tier minimum total jars must be positive."));
            if (tier.Value <= 0) errors.Add(new("skill.powerTier.value.invalid", tierPath + ".value", "Power tier value must be positive."));
            if (tier.Value > ContentValidation.MaxCombatInput) errors.Add(new("skill.powerTier.value.tooLarge", tierPath + ".value", $"Power tier value must not exceed {ContentValidation.MaxCombatInput}."));
            if (tier.MaxTargets <= 0) errors.Add(new("skill.powerTier.maxTargets.invalid", tierPath + ".maxTargets", "Power tier maxTargets must be positive."));
            if (tier.Range <= 0) errors.Add(new("skill.powerTier.range.invalid", tierPath + ".range", "Power tier range must be positive."));
            if (!Enum.IsDefined(tier.Effect)) errors.Add(new("skill.powerTier.effect.invalid", tierPath + ".effect", "Power tier effect is invalid."));
            if (!Enum.IsDefined(tier.TargetSide)) errors.Add(new("skill.powerTier.targetSide.invalid", tierPath + ".targetSide", "Power tier targetSide is invalid."));
            if (!Enum.IsDefined(tier.TargetMode)) errors.Add(new("skill.powerTier.targetMode.invalid", tierPath + ".targetMode", "Power tier targetMode is invalid."));
            if (tier.PatternWidth <= 0) errors.Add(new("skill.powerTier.patternWidth.invalid", tierPath + ".patternWidth", "Power tier attack pattern width must be positive."));
            if (tier.PatternWidth > ContentValidation.MaxHitCount) errors.Add(new("skill.powerTier.patternWidth.tooLarge", tierPath + ".patternWidth", "Power tier attack pattern width exceeds the supported bound."));
            if (tier.Affected is { } affected && !Enum.IsDefined(affected))
                errors.Add(new("skill.powerTier.affected.invalid", tierPath + ".affected", "Power tier affected side is invalid."));
            if (tier.Blocker is { } tierBlocker && !Enum.IsDefined(tierBlocker))
                errors.Add(new("skill.powerTier.blocker.invalid", tierPath + ".blocker", "Power tier blocker rule is invalid."));
            var effectiveAffected = tier.EffectiveAffected;
            if (tier.Effect == SkillEffect.Damage
                && (effectiveAffected == PatternAffectedSide.Ally || (tier.AllowSelf && effectiveAffected != PatternAffectedSide.Both)))
                errors.Add(new("skill.powerTier.combo.invalid", tierPath, "Damage levels must affect enemies (or Both for friendly fire) and cannot allow self unless Both."));
            if (tier.Effect == SkillEffect.Heal && effectiveAffected != PatternAffectedSide.Ally)
                errors.Add(new("skill.powerTier.combo.invalid", tierPath, "Heal levels must affect allies."));
            if (!tier.RequiresOccupant && tier.TargetMode == WeaponTargetMode.Single)
                errors.Add(new("skill.powerTier.pattern.single.requiresOccupant", tierPath + ".requiresOccupant",
                    "A single-target power tier requires an occupant; only Group/Random patterns may be cast on empty cells."));
            if ((tier.PatternWidth > 1 || tier.Affected is not null || !tier.RequiresOccupant || tier.CenterAnchored)
                && !tier.CenterAnchored)
                errors.Add(new("skill.powerTier.pattern.centerAnchored.required", tierPath + ".centerAnchored",
                    "A power tier declaring any new targeting-form field must explicitly declare centerAnchored=true."));

            if (tier.Effects is not null)
            {
                if (tier.Effects.Count == 0)
                    errors.Add(new("skill.powerTier.effects.empty", tierPath + ".effects", "Explicit effects must not be empty."));
                else if (tier.Effects.Count > DamageChannelRules.MaxChannelCount)
                    errors.Add(new("skill.powerTier.effects.count", tierPath + ".effects", $"A skill level may carry at most {DamageChannelRules.MaxChannelCount} effect components."));
                foreach (var component in tier.Effects)
                {
                    if (component is null)
                    {
                        errors.Add(new("skill.powerTier.effect.missing", tierPath + ".effects", "Skill effect component must not be null."));
                        continue;
                    }
                    if (component.Amount == 0)
                        errors.Add(new("skill.powerTier.effect.amount", tierPath + ".effects", "Skill effect amount must be non-zero."));
                    if (component.Amount < -ContentValidation.MaxCombatInput || component.Amount > ContentValidation.MaxCombatInput)
                        errors.Add(new("skill.powerTier.effect.amount.tooLarge", tierPath + ".effects", $"Skill effect amounts must be within ±{ContentValidation.MaxCombatInput}."));
                    if (component.Channel is { } channel && !Enum.IsDefined(channel))
                        errors.Add(new("skill.powerTier.effect.channel", tierPath + ".effects", "Skill effect channel is invalid."));
                    if (tier.Effect == SkillEffect.Heal && (component.Channel is not null || component.Amount >= 0))
                        errors.Add(new("skill.powerTier.effect.sign", tierPath + ".effects", "Heal components must be negative and have no channel."));
                    if (tier.Effect == SkillEffect.Damage && component.Amount <= 0)
                        errors.Add(new("skill.powerTier.effect.sign", tierPath + ".effects", "Damage components must be positive."));
                }
            }
            if (tier.TargetMode == WeaponTargetMode.Single && tier.MaxTargets != 1)
                errors.Add(new("skill.powerTier.maxTargets.invalid", tierPath + ".maxTargets", "Single-target levels require maxTargets = 1."));
            if (tier.HitCount <= 0)
                errors.Add(new("skill.powerTier.hitCount.invalid", tierPath + ".hitCount", "Skill hitCount must be positive."));
            if (tier.HitCount > ContentValidation.MaxHitCount)
                errors.Add(new("skill.powerTier.hitCount.tooLarge", tierPath + ".hitCount", $"Skill hitCount must not exceed {ContentValidation.MaxHitCount}."));
            if (tier.SegmentMultipliersBasisPoints is { } segmentMultipliers)
            {
                if (segmentMultipliers.Count != tier.HitCount)
                    errors.Add(new("skill.powerTier.segmentMultipliers.count", tierPath + ".segmentMultipliersBasisPoints", "Segment multiplier count must match hitCount."));
                if (segmentMultipliers.Any(value => value <= 0))
                    errors.Add(new("skill.powerTier.segmentMultipliers.invalid", tierPath + ".segmentMultipliersBasisPoints", "Segment multipliers must be positive."));
                if (segmentMultipliers.Any(value => value > ContentValidation.MaxCombatInput))
                    errors.Add(new("skill.powerTier.segmentMultipliers.tooLarge", tierPath + ".segmentMultipliersBasisPoints", $"Segment multipliers must not exceed {ContentValidation.MaxCombatInput}."));
            }
            if (tier.AttackKind is null)
            {
                if (tier.AttributeCoefficientBasisPoints != 0)
                    errors.Add(new("skill.powerTier.coefficient.source", tierPath + ".attributeCoefficientBasisPoints", "An attribute coefficient requires an attack attribute source."));
            }
            else
            {
                if (!Enum.IsDefined(tier.AttackKind.Value))
                    errors.Add(new("skill.powerTier.attackKind.invalid", tierPath + ".attackKind", "Skill attack kind is invalid."));
                if (tier.AttributeCoefficientBasisPoints <= 0)
                    errors.Add(new("skill.powerTier.coefficient.invalid", tierPath + ".attributeCoefficientBasisPoints", "Attribute-scaled skills require a positive coefficient."));
                if (tier.AttributeCoefficientBasisPoints > ContentValidation.MaxCombatInput)
                    errors.Add(new("skill.powerTier.coefficient.tooLarge", tierPath + ".attributeCoefficientBasisPoints", $"Skill coefficient must not exceed {ContentValidation.MaxCombatInput}."));
                if (tier.Effect != SkillEffect.Damage
                    || effectiveAffected == PatternAffectedSide.Ally
                    || (tier.AllowSelf && effectiveAffected != PatternAffectedSide.Both))
                    errors.Add(new("skill.powerTier.attack.combo", tierPath, "Attribute-scaled skill panels must affect enemies (or Both for friendly fire) and cannot allow self unless Both."));
                var panel = tier.EffectiveEffects;
                if (panel.Count == 0 || panel.Any(component => component.Channel is null || component.Amount <= 0))
                    errors.Add(new("skill.powerTier.attack.panel", tierPath + ".effects", "Attribute-scaled skill panels require positive damage amounts on explicit damage channels."));
                else if (panel.Sum(component => component.Amount) != tier.Value)
                    errors.Add(new("skill.powerTier.attack.panelTotal", tierPath + ".value", "Value must equal the sum of the attribute-scaled skill panel amounts."));
            }
        }

        foreach (var level in new[] { 1, 2, 3 })
        {
            if (!levels.Contains(level))
                errors.Add(new("skill.powerTier.level.missing", $"{path}.powerTiers", $"Skill is missing effect level {level}."));
        }
        var byLevel = tiers.Where(t => t is not null && t.Level is >= 1 and <= 3).GroupBy(t => t.Level)
            .ToDictionary(g => g.Key, g => g.First());
        if (byLevel.TryGetValue(1, out var l1) && byLevel.TryGetValue(2, out var l2) && l2.MinimumTotalJars <= l1.MinimumTotalJars)
            errors.Add(new("skill.powerTier.threshold.order", $"{path}.powerTiers", "Level 2 must require strictly more Jars than level 1."));
        if (byLevel.TryGetValue(2, out var m) && byLevel.TryGetValue(3, out var l3) && l3.MinimumTotalJars <= m.MinimumTotalJars)
            errors.Add(new("skill.powerTier.threshold.order", $"{path}.powerTiers", "Level 3 must require strictly more Jars than level 2."));
        return errors;
    }
}
