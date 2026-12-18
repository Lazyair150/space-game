using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AtbDuel.Contracts;
using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using CoreContentError = AtbDuel.Core.Content.ContentError;
using CoreContentErrorCode = AtbDuel.Core.Content.ContentErrorCode;
using CoreDuelError = AtbDuel.Core.Errors.DuelError;
using CoreDuelErrorCode = AtbDuel.Core.Errors.DuelErrorCode;

namespace AtbDuel.Runtime;

/// <summary>Contracts DTO ↔ Core 内部模型映射与内容哈希；全部 internal，宿主不可见。</summary>
internal static class ContentMapper
{
    public static bool TryBuildContent(
        DuelContentPack? pack,
        out DuelContent? content,
        out IReadOnlyList<DuelError> errors)
    {
        content = null;
        if (pack is null)
        {
            errors = [new DuelError(DuelErrorCode.ContentInvalid, "$", "内容包为空。")];
            return false;
        }

        var result = ContentLoader.LoadFromInput(ToInput(pack));
        if (!result.Success)
        {
            errors = result.Errors.Select(ToContract).ToArray();
            return false;
        }

        content = result.Content!;
        errors = Array.Empty<DuelError>();
        return true;
    }

    private static ContentPackInput ToInput(DuelContentPack pack)
    {
        var categories = pack.Categories?.Select(item => item is null
            ? null!
            : new CategoryInput
            {
                Id = item.Id,
                Name = item.Name,
                Note = item.Note,
            }).ToList();

        var characters = pack.Characters?.Select(item => item is null
            ? null!
            : new CharacterInput
            {
                Id = item.Id,
                Name = item.Name,
                Persona = item.Persona,
                MaxHp = item.MaxHp,
                BaseTick = item.BaseTick,
                AllowedCategories = item.AllowedCategories?.ToList(),
            }).ToList();

        var weapons = pack.Weapons?.Select(item => item is null
            ? null!
            : new WeaponInput
            {
                Id = item.Id,
                Name = item.Name,
                Category = item.Category,
                HitCount = item.HitCount,
                DamagePerHit = item.DamagePerHit,
                Range = item.Range,
                TargetMode = item.TargetMode.ToString(),
                TickModifier = item.TickModifier,
                Weight = item.Weight,
                Note = item.Note,
            }).ToList();

        var skills = pack.Skills?.Select(item => item is null
            ? null!
            : new SkillInput
            {
                Id = item.Id,
                Category = item.Category,
                Name = item.Name,
                Effect = item.Effect.ToString(),
                TargetSide = item.TargetSide.ToString(),
                Range = item.Range,
                TargetMode = item.TargetMode.ToString(),
                Value = item.Value,
                MaxTargets = item.MaxTargets,
                AllowSelf = item.AllowSelf,
                Note = item.Note,
            }).ToList();

        return new ContentPackInput
        {
            ContentVersion = pack.ContentVersion,
            Ruleset = pack.Ruleset is null
                ? null
                : new RulesetInput
                {
                    CellsPerSide = pack.Ruleset.CellsPerSide,
                    UnitsPerSide = pack.Ruleset.UnitsPerSide,
                    HandSize = pack.Ruleset.HandSize,
                    WeaponsPerUnit = pack.Ruleset.WeaponsPerUnit,
                },
            Categories = categories,
            Characters = characters,
            Weapons = weapons,
            Skills = skills,
        };
    }

    public static DuelRuleset ToContract(Ruleset ruleset) =>
        new(ruleset.CellsPerSide, ruleset.UnitsPerSide, ruleset.HandSize, ruleset.WeaponsPerUnit);

    public static DuelSetupSubmission ToContract(SetupSubmission setup) =>
        new(setup.Units
            .Select(unit => new DuelSetupUnit(
                unit.CharacterId.Value,
                unit.CurrentWeaponDefId.Value,
                unit.ReserveWeaponDefId.Value,
                unit.Cell))
            .ToArray());

    public static DuelActionPlan ToContract(ActionPlan plan) =>
        new(
            MapOrder(plan.Order),
            new DuelPrepAction(MapPrep(plan.Prep.Kind), plan.Prep.TargetUnitId?.Value),
            new DuelCombatAction(MapCombat(plan.Combat.Kind), plan.Combat.TargetUnitId?.Value));

    public static SetupSubmission? ToCore(DuelSetupSubmission? submission)
    {
        if (submission?.Units is null)
            return null;

        var units = ImmutableArray.CreateBuilder<SetupUnit>(submission.Units.Count);
        foreach (var unit in submission.Units)
        {
            if (unit is null)
                return null;
            units.Add(new SetupUnit(
                new CharacterId(unit.CharacterId ?? string.Empty),
                new WeaponDefId(unit.CurrentWeaponDefId ?? string.Empty),
                new WeaponDefId(unit.ReserveWeaponDefId ?? string.Empty),
                unit.Cell));
        }

        return new SetupSubmission(units.ToImmutable());
    }

    public static ActionPlan? ToCore(DuelActionPlan? plan)
    {
        if (plan is null)
            return null;
        if (plan.Prep is null || plan.Combat is null)
            return null;
        if (!Enum.IsDefined(plan.Order) || !Enum.IsDefined(plan.Prep.Kind) || !Enum.IsDefined(plan.Combat.Kind))
            return null;

        var prep = new PrepAction(
            MapPrep(plan.Prep.Kind),
            plan.Prep.TargetUnitId is null ? null : new UnitId(plan.Prep.TargetUnitId));
        var combat = new CombatAction(
            MapCombat(plan.Combat.Kind),
            plan.Combat.TargetUnitId is null ? null : new UnitId(plan.Combat.TargetUnitId));
        return new ActionPlan(MapOrder(plan.Order), prep, combat);
    }

    public static DuelError ToContract(CoreDuelError error) =>
        new(MapCoreErrorCode(error.Code), null, error.Detail);

    public static DuelError ToContract(CoreContentError error) =>
        new(MapContentErrorCode(error.Code), error.Path, error.Message);

    public static DuelErrorCode MapCoreErrorCode(CoreDuelErrorCode code) => code switch
    {
        CoreDuelErrorCode.InvalidPhase => DuelErrorCode.InvalidPhase,
        CoreDuelErrorCode.WrongSide => DuelErrorCode.WrongSide,
        CoreDuelErrorCode.SetupAlreadySubmitted => DuelErrorCode.SetupAlreadySubmitted,
        CoreDuelErrorCode.InvalidSetup => DuelErrorCode.InvalidSetup,
        CoreDuelErrorCode.NoPendingAction => DuelErrorCode.NoPendingAction,
        CoreDuelErrorCode.InvalidPlan => DuelErrorCode.InvalidPlan,
        CoreDuelErrorCode.NoValidSwapTarget => DuelErrorCode.NoValidSwapTarget,
        CoreDuelErrorCode.NoReserveWeapon => DuelErrorCode.NoReserveWeapon,
        CoreDuelErrorCode.TargetRequired => DuelErrorCode.TargetRequired,
        CoreDuelErrorCode.TargetNotAllowed => DuelErrorCode.TargetNotAllowed,
        CoreDuelErrorCode.TargetInvalid => DuelErrorCode.TargetInvalid,
        CoreDuelErrorCode.SkillUnavailable => DuelErrorCode.SkillUnavailable,
        CoreDuelErrorCode.NoSkillTarget => DuelErrorCode.NoSkillTarget,
        CoreDuelErrorCode.CannotAdvanceTick => DuelErrorCode.CannotAdvanceTick,
        _ => throw new InvalidOperationException($"未覆盖的核心错误码：{code}"),
    };

    public static DuelErrorCode MapContentErrorCode(CoreContentErrorCode code) => code switch
    {
        CoreContentErrorCode.InvalidJson => DuelErrorCode.ContentInvalidJson,
        CoreContentErrorCode.MissingContentVersion => DuelErrorCode.ContentMissingVersion,
        CoreContentErrorCode.InvalidRuleset => DuelErrorCode.ContentInvalidRuleset,
        CoreContentErrorCode.InvalidCategory => DuelErrorCode.ContentInvalidCategory,
        CoreContentErrorCode.InvalidCharacter => DuelErrorCode.ContentInvalidCharacter,
        CoreContentErrorCode.InvalidWeapon => DuelErrorCode.ContentInvalidWeapon,
        CoreContentErrorCode.InvalidSkill => DuelErrorCode.ContentInvalidSkill,
        CoreContentErrorCode.DuplicateId => DuelErrorCode.ContentDuplicateId,
        CoreContentErrorCode.UnknownReference => DuelErrorCode.ContentUnknownReference,
        CoreContentErrorCode.DuplicateSkillForCategory => DuelErrorCode.ContentDuplicateSkillForCategory,
        CoreContentErrorCode.InvalidSkillTargeting => DuelErrorCode.ContentInvalidSkillTargeting,
        CoreContentErrorCode.TooFewCharacters => DuelErrorCode.ContentTooFewCharacters,
        CoreContentErrorCode.InfeasibleEquipment => DuelErrorCode.ContentInfeasibleEquipment,
        _ => throw new InvalidOperationException($"未覆盖的内容错误码：{code}"),
    };

    public static DuelSide MapSide(Side side) => side switch
    {
        Side.Player0 => DuelSide.Player0,
        Side.Player1 => DuelSide.Player1,
        _ => throw new InvalidOperationException($"未覆盖的阵营：{side}"),
    };

    public static Side MapSide(DuelSide side) => side switch
    {
        DuelSide.Player0 => Side.Player0,
        DuelSide.Player1 => Side.Player1,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "未知的对局方。"),
    };

    public static bool IsValidSide(DuelSide side) => side is DuelSide.Player0 or DuelSide.Player1;

    public static DuelPhase MapPhase(Phase phase) => phase switch
    {
        Phase.Setup => DuelPhase.Setup,
        Phase.Reveal => DuelPhase.Reveal,
        Phase.Battle => DuelPhase.Battle,
        Phase.GameOver => DuelPhase.GameOver,
        _ => throw new InvalidOperationException($"未覆盖的阶段：{phase}"),
    };

    public static DuelWinner MapWinner(Winner winner) => winner switch
    {
        Winner.None => DuelWinner.None,
        Winner.Player0 => DuelWinner.Player0,
        Winner.Player1 => DuelWinner.Player1,
        Winner.Draw => DuelWinner.Draw,
        _ => throw new InvalidOperationException($"未覆盖的胜负值：{winner}"),
    };

    public static DuelActionOrder MapOrder(ActionOrder order) => order switch
    {
        ActionOrder.PrepFirst => DuelActionOrder.PrepFirst,
        ActionOrder.CombatFirst => DuelActionOrder.CombatFirst,
        _ => throw new InvalidOperationException($"未覆盖的执行顺序：{order}"),
    };

    public static ActionOrder MapOrder(DuelActionOrder order) => order switch
    {
        DuelActionOrder.PrepFirst => ActionOrder.PrepFirst,
        DuelActionOrder.CombatFirst => ActionOrder.CombatFirst,
        _ => throw new ArgumentOutOfRangeException(nameof(order), order, "未知的执行顺序。"),
    };

    public static DuelPrepKind MapPrep(PrepKind kind) => kind switch
    {
        PrepKind.None => DuelPrepKind.None,
        PrepKind.Swap => DuelPrepKind.Swap,
        PrepKind.Switch => DuelPrepKind.Switch,
        _ => throw new InvalidOperationException($"未覆盖的整备操作：{kind}"),
    };

    public static PrepKind MapPrep(DuelPrepKind kind) => kind switch
    {
        DuelPrepKind.None => PrepKind.None,
        DuelPrepKind.Swap => PrepKind.Swap,
        DuelPrepKind.Switch => PrepKind.Switch,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的整备操作。"),
    };

    public static DuelCombatKind MapCombat(CombatKind kind) => kind switch
    {
        CombatKind.None => DuelCombatKind.None,
        CombatKind.Attack => DuelCombatKind.Attack,
        CombatKind.Skill => DuelCombatKind.Skill,
        _ => throw new InvalidOperationException($"未覆盖的交战操作：{kind}"),
    };

    public static CombatKind MapCombat(DuelCombatKind kind) => kind switch
    {
        DuelCombatKind.None => CombatKind.None,
        DuelCombatKind.Attack => CombatKind.Attack,
        DuelCombatKind.Skill => CombatKind.Skill,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的交战操作。"),
    };

    public static DuelOperationKind MapOperation(OperationKind kind) => kind switch
    {
        OperationKind.Swap => DuelOperationKind.Swap,
        OperationKind.Switch => DuelOperationKind.Switch,
        OperationKind.Attack => DuelOperationKind.Attack,
        OperationKind.Skill => DuelOperationKind.Skill,
        _ => throw new InvalidOperationException($"未覆盖的操作种类：{kind}"),
    };

    public static DuelSkipReason MapSkipReason(SkipReason reason) => reason switch
    {
        SkipReason.TargetUnavailable => DuelSkipReason.TargetUnavailable,
        SkipReason.TargetNotAdjacent => DuelSkipReason.TargetNotAdjacent,
        SkipReason.NoReserveWeapon => DuelSkipReason.NoReserveWeapon,
        SkipReason.NoCurrentWeapon => DuelSkipReason.NoCurrentWeapon,
        SkipReason.SkillUnavailable => DuelSkipReason.SkillUnavailable,
        SkipReason.NoValidTarget => DuelSkipReason.NoValidTarget,
        SkipReason.TargetInvalid => DuelSkipReason.TargetInvalid,
        _ => throw new InvalidOperationException($"未覆盖的跳过原因：{reason}"),
    };

    public static DuelRandomPurpose MapRandomPurpose(RandomPurpose purpose) => purpose switch
    {
        RandomPurpose.ReadyTieBreak => DuelRandomPurpose.ReadyTieBreak,
        RandomPurpose.RandomAttackTarget => DuelRandomPurpose.RandomAttackTarget,
        RandomPurpose.RandomSkillTarget => DuelRandomPurpose.RandomSkillTarget,
        _ => throw new InvalidOperationException($"未覆盖的随机用途：{purpose}"),
    };

    /// <summary>
    /// 稳定的内容指纹：按内容定义顺序对规范化字段做长度前缀拼接后取 SHA-256 十六进制。
    /// 与源 JSON 的空白/字段顺序无关，但对内容值或列表顺序敏感；回放据此拒绝不同内容。
    /// </summary>
    public static string ComputeContentHash(DuelContent content)
    {
        var sb = new StringBuilder(4096);

        void Field(string? value)
        {
            if (value is null)
            {
                sb.Append('~');
            }
            else
            {
                sb.Append(value.Length.ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(value);
            }

            sb.Append('|');
        }

        void Int(int value) => Field(value.ToString(CultureInfo.InvariantCulture));

        Field("pack");
        Field(content.ContentVersion);
        Int(content.Ruleset.CellsPerSide);
        Int(content.Ruleset.UnitsPerSide);
        Int(content.Ruleset.HandSize);
        Int(content.Ruleset.WeaponsPerUnit);

        Field("categories");
        Int(content.Categories.Length);
        foreach (var category in content.Categories)
        {
            Field(category.Id.Value);
            Field(category.Name);
            Field(category.Note);
        }

        Field("characters");
        Int(content.Characters.Length);
        foreach (var character in content.Characters)
        {
            Field(character.Id.Value);
            Field(character.Name);
            Field(character.Persona);
            Int(character.MaxHp);
            Int(character.BaseTick);
            Int(character.AllowedCategories.Length);
            foreach (var category in character.AllowedCategories)
                Field(category.Value);
        }

        Field("weapons");
        Int(content.Weapons.Length);
        foreach (var weapon in content.Weapons)
        {
            Field(weapon.Id.Value);
            Field(weapon.Name);
            Field(weapon.Category.Value);
            Int(weapon.HitCount);
            Int(weapon.DamagePerHit);
            Int(weapon.Range);
            Field(weapon.TargetMode.ToString());
            Int(weapon.TickModifier);
            Field(weapon.Weight);
            Field(weapon.Note);
        }

        Field("skills");
        Int(content.Skills.Length);
        foreach (var skill in content.Skills)
        {
            Field(skill.Id.Value);
            Field(skill.Category.Value);
            Field(skill.Name);
            Field(skill.Effect.ToString());
            Field(skill.TargetSide.ToString());
            Int(skill.Range);
            Field(skill.TargetMode.ToString());
            Int(skill.Value);
            Int(skill.MaxTargets);
            Field(skill.AllowSelf ? "1" : "0");
            Field(skill.Note);
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
