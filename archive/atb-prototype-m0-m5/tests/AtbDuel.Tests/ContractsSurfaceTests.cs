using System.Reflection;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>
/// 公开面快照测试：锁定 Contracts 公开类型/关键 DTO 属性、Runtime 唯一入口 DuelSession 的方法集合，
/// 以及程序集分层。任何公开契约改动都必须同步升版并更新本测试。
/// </summary>
public sealed class ContractsSurfaceTests
{
    private static string TypeName(Type type)
    {
        if (type.IsByRef)
            type = type.GetElementType()!;

        if (!type.IsGenericType)
            return type.Name;

        var genericName = type.GetGenericTypeDefinition().Name.Split('`')[0];
        return $"{genericName}<{string.Join(",", type.GetGenericArguments().Select(TypeName))}>";
    }

    private static string[] PublicMethodSignatures(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method =>
                $"{method.Name}({string.Join(",", method.GetParameters().Select(parameter => $"{(parameter.IsOut ? "out " : "")}{TypeName(parameter.ParameterType)}"))}):{TypeName(method.ReturnType)}")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

    private static string[] PublicPropertySignatures(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(property => $"{property.Name}:{TypeName(property.PropertyType)}")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void ContractsPublicTypesAndVersionArePinned()
    {
        var contracts = typeof(DuelApiVersion).Assembly;
        var actual = contracts.GetExportedTypes()
            .Select(type => type.FullName ?? type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var expected = new[]
        {
            "DuelActionCommittedEvent", "DuelActionEndedEvent", "DuelActionOrder", "DuelActionPlan",
            "DuelActionPreview", "DuelApiVersion", "DuelBattleStartedEvent", "DuelCategoryDef",
            "DuelCharacterDef", "DuelCombatAction", "DuelCombatKind", "DuelCommandResult",
            "DuelContentPack", "DuelDamageAppliedEvent", "DuelEffectKind", "DuelError", "DuelErrorCode",
            "DuelEvent", "DuelGameEndedEvent", "DuelHealAppliedEvent", "DuelMatchRevealedEvent",
            "DuelOperationKind", "DuelOperationSkippedEvent", "DuelPhase", "DuelPlayerSnapshot",
            "DuelPositionSwappedEvent", "DuelPrepAction", "DuelPrepKind", "DuelPreviewResult",
            "DuelRandomPurpose", "DuelRandomResolvedEvent", "DuelReadySelectedEvent", "DuelReplay",
            "DuelReplayAdvanceTickCommand", "DuelReplayBeginBattleCommand", "DuelReplayCommand",
            "DuelReplaySetupCommand", "DuelReplaySubmitPlanCommand", "DuelRoundEndedEvent",
            "DuelRoundStartedEvent", "DuelRuleset", "DuelSetupLockedEvent", "DuelSetupSubmission",
            "DuelSetupUnit", "DuelSide", "DuelSkillCastEvent", "DuelSkillDef", "DuelSkipReason",
            "DuelSnapshot", "DuelTargetMode", "DuelTargetSide", "DuelTickAdvancedEvent",
            "DuelUnitAdvancedEvent", "DuelUnitDiedEvent", "DuelUnitProgress", "DuelUnitRemovedEvent",
            "DuelUnitSnapshot", "DuelUnitTickCap", "DuelWeaponConsumedEvent", "DuelWeaponDef",
            "DuelWeaponSnapshot", "DuelWeaponSwitchedEvent", "DuelWinner",
        }.Select(name => "AtbDuel.Contracts." + name)
         .OrderBy(name => name, StringComparer.Ordinal)
         .ToArray();

        Assert.Equal(expected, actual);
        Assert.Equal("1.0.0-preview.1", DuelApiVersion.Version);
        Assert.Equal(1, DuelApiVersion.Major);
        Assert.Equal(0, DuelApiVersion.Minor);
        Assert.Equal(0, DuelApiVersion.Patch);
    }

    [Fact]
    public void RuntimeExportsOnlyDuelSessionFacade()
    {
        var runtime = typeof(AtbDuel.Runtime.DuelSession).Assembly;
        Assert.Equal(
            new[] { "AtbDuel.Runtime.DuelSession" },
            runtime.GetExportedTypes().Select(type => type.FullName).OrderBy(name => name, StringComparer.Ordinal));

        var sessionType = runtime.GetType("AtbDuel.Runtime.DuelSession", throwOnError: true)!;
        Assert.Equal(
            new[]
            {
                "AdvanceTick():DuelCommandResult",
                "BeginBattle():DuelCommandResult",
                "ExportReplay():DuelReplay",
                "GetEvents(DuelSide,Int64):IReadOnlyList<DuelEvent>",
                "GetSnapshot(DuelSide):DuelSnapshot",
                "PreviewPlan(DuelSide,DuelActionPlan):DuelPreviewResult",
                "SubmitPlan(DuelSide,DuelActionPlan):DuelCommandResult",
                "SubmitSetup(DuelSide,DuelSetupSubmission):DuelCommandResult",
                "TryCreate(DuelContentPack,UInt64,out DuelSession,out IReadOnlyList<DuelError>):Boolean",
                "TryFromReplay(DuelContentPack,DuelReplay,out DuelSession,out IReadOnlyList<DuelError>):Boolean",
            },
            PublicMethodSignatures(sessionType));
        Assert.Empty(PublicPropertySignatures(sessionType));
    }

    [Fact]
    public void CoreExportsNoPublicTypesAndLayeringIsIntact()
    {
        var contracts = typeof(DuelApiVersion).Assembly;
        var core = Assembly.Load("AtbDuel.Core");
        var runtime = Assembly.Load("AtbDuel.Runtime");

        Assert.Empty(core.GetExportedTypes());

        static string[] ProjectRefs(Assembly assembly) =>
            assembly.GetReferencedAssemblies()
                .Select(name => name.Name ?? string.Empty)
                .Where(name => name.StartsWith("AtbDuel.", StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

        Assert.Empty(ProjectRefs(contracts));
        Assert.Empty(ProjectRefs(core));
        Assert.Equal(new[] { "AtbDuel.Contracts", "AtbDuel.Core" }, ProjectRefs(runtime));
    }

    [Fact]
    public void KeyDtoPropertiesArePinned()
    {
        var contracts = typeof(DuelApiVersion).Assembly;
        var expected = new Dictionary<string, string[]>
        {
            ["DuelWeaponSnapshot"] = ["DefId:String", "Id:String", "Revealed:Boolean"],
            ["DuelUnitSnapshot"] =
            [
                "Acted:Boolean", "Cell:Int32", "CharacterId:String", "CurrentWeapon:DuelWeaponSnapshot",
                "Dead:Boolean", "HasHiddenReserve:Boolean", "Hp:Int32", "Id:String", "MaxHp:Int32",
                "Owner:DuelSide", "Progress:Int32", "ReserveWeapon:DuelWeaponSnapshot", "TickCap:Int32",
            ],
            ["DuelPlayerSnapshot"] =
            [
                "Hand:IReadOnlyList<String>", "Setup:DuelSetupSubmission", "SetupLocked:Boolean", "Side:DuelSide",
            ],
            ["DuelSnapshot"] =
            [
                "ContentHash:String", "ContentVersion:String", "PendingUnitId:String", "Phase:DuelPhase",
                "Players:IReadOnlyList<DuelPlayerSnapshot>", "Revision:Int32", "Round:Int32",
                "Ruleset:DuelRuleset", "TickCount:Int32", "Units:IReadOnlyList<DuelUnitSnapshot>",
                "Viewer:DuelSide", "Winner:DuelWinner",
            ],
            ["DuelActionPreview"] =
            [
                "AttackCandidates:IReadOnlyList<String>", "AttackRange:Int32", "ContainsRandom:Boolean",
                "DeterministicEvents:IReadOnlyList<DuelEvent>", "EffectiveWeaponDefId:String",
                "IsBarehand:Boolean", "Order:DuelActionOrder", "SkillCandidates:IReadOnlyList<String>",
                "SkillId:String", "SkillPromotedWeaponInstanceId:String", "SkillWeaponInstanceId:String",
                "UnitId:String", "ViewCell:Int32",
            ],
            ["DuelActionPlan"] =
            [
                "Combat:DuelCombatAction", "Order:DuelActionOrder", "Prep:DuelPrepAction",
            ],
            ["DuelError"] = ["Code:DuelErrorCode", "Detail:String", "Path:String"],
            ["DuelCommandResult"] =
            [
                "Error:DuelError", "Events:IReadOnlyList<DuelEvent>", "Revision:Int32", "Success:Boolean",
            ],
            ["DuelPreviewResult"] =
            [
                "Error:DuelError", "Preview:DuelActionPreview", "Success:Boolean",
            ],
            ["DuelReplay"] =
            [
                "ApiVersion:String", "Commands:IReadOnlyList<DuelReplayCommand>", "ContentHash:String",
                "ContentVersion:String", "Ruleset:DuelRuleset", "Seed:UInt64",
            ],
        };

        foreach (var (typeName, properties) in expected)
        {
            var type = contracts.GetType("AtbDuel.Contracts." + typeName, throwOnError: true)!;
            Assert.Equal(properties, PublicPropertySignatures(type));
        }
    }

    [Fact]
    public void EnumMemberNamesArePinned()
    {
        Assert.Equal(
            new[]
            {
                "InvalidPhase", "WrongSide", "SetupAlreadySubmitted", "InvalidSetup", "NoPendingAction",
                "InvalidPlan", "NoValidSwapTarget", "NoReserveWeapon", "TargetRequired", "TargetNotAllowed",
                "TargetInvalid", "SkillUnavailable", "NoSkillTarget", "CannotAdvanceTick",
                "ContentInvalid", "ContentInvalidJson", "ContentMissingVersion", "ContentInvalidRuleset",
                "ContentInvalidCategory", "ContentInvalidCharacter", "ContentInvalidWeapon",
                "ContentInvalidSkill", "ContentDuplicateId", "ContentUnknownReference",
                "ContentDuplicateSkillForCategory", "ContentInvalidSkillTargeting", "ContentTooFewCharacters",
                "ContentInfeasibleEquipment", "ReplayInvalid", "ReplayContentMismatch",
            },
            Enum.GetNames<DuelErrorCode>());

        Assert.Equal(
            new[]
            {
                "None", "Swap", "Switch",
            },
            Enum.GetNames<DuelPrepKind>());
        Assert.Equal(
            new[]
            {
                "None", "Attack", "Skill",
            },
            Enum.GetNames<DuelCombatKind>());
        Assert.Equal(
            new[]
            {
                "Swap", "Switch", "Attack", "Skill",
            },
            Enum.GetNames<DuelOperationKind>());
        Assert.Equal(
            new[]
            {
                "TargetUnavailable", "TargetNotAdjacent", "NoReserveWeapon", "NoCurrentWeapon",
                "SkillUnavailable", "NoValidTarget", "TargetInvalid",
            },
            Enum.GetNames<DuelSkipReason>());
        Assert.Equal(
            new[]
            {
                "ReadyTieBreak", "RandomAttackTarget", "RandomSkillTarget",
            },
            Enum.GetNames<DuelRandomPurpose>());
    }
}
