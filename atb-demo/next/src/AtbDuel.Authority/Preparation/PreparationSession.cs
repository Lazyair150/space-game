using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// 由 Authority 持有的战前准备会话，负责玩家阵容、装备、技能槽安装、
/// 技能订单配置、阵位、锁定、揭示，以及一次性编译
/// 为真实 AuthoritySession。全部状态均为私有；调用方只能获取按席位过滤的视图。
/// </summary>
public sealed partial class PreparationSession
{
    public const int SupportedWeaponsPerUnit = 2;
    public const int MaxOrderRequirements = 9;
    public const long MaxOrderTotalJars = 99;

    /// <summary>
    /// 席位阵容中由单个角色个体拥有的装配关系，包含装备与技能槽安装。
    /// 它不包含部署信息（阵容槽位索引、战场位置）；部署属于
    /// 由 <see cref="_deployments"/> 单独持有的关系。
    /// </summary>
    internal sealed record Composition(
        string CharacterInstanceId,
        string RoleId,
        string? CurrentWeaponId,
        string? ReserveWeaponId,
        string? CurrentWeaponInstanceId,
        string? ReserveWeaponInstanceId,
        IReadOnlyList<PreparationProducerSelection> Producers,
        IReadOnlyList<PreparationWorkbenchSelection> Workbenches,
        IReadOnlyList<SkillInstanceId> CharacterSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> CurrentWeaponSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> ReserveWeaponSkillInstanceIds,
        IReadOnlyList<string> ArmorIds,
        IReadOnlyList<string> ArmorInstanceIds)
    {
        public IEnumerable<SkillInstanceId> AllSkillIds =>
            CharacterSkillInstanceIds.Concat(CurrentWeaponSkillInstanceIds).Concat(ReserveWeaponSkillInstanceIds);
    }

    private readonly ContentPackV2 _content;
    private readonly ICharacterDomainBackendFactory? _backendFactory;
    private readonly Dictionary<string, RoleCoreDefinition> _roles;
    private readonly Dictionary<string, WeaponDefinition> _weapons;
    private readonly Dictionary<string, ArmorDefinition> _armors;
    private readonly BattlefieldDefinition _battlefield;
    private readonly PhaseGraphDefinition _phaseGraph;
    private readonly TempoDefinition _tempo;
    private readonly VisibilityDefinition _visibility;
    private readonly RuleSetDefinition _ruleSet;
    private readonly int[] _seatCapacity;
    private readonly int[] _seatUnitOffset;
    private readonly int _maxSeatsPerSide;
    // 每个角色个体只有一份装配关系；在席位范围内以角色个体 ID 为键。
    private readonly Dictionary<string, Composition>[] _compositions;
    // 部署关系记录每个阵容槽位由哪个角色个体占据。槽位本身不拥有
    // 装备或配置。
    private readonly string?[][] _deployments;
    // 阵位是由 Authority 单独持有的关系；阵容身份与装配配置都不拥有战场位置。
    private readonly int?[][] _positions;
    // 技能个体归玩家席位所有。角色/武器装配只保存
    // 指向该库存的安装引用。
    private readonly SkillLibrary[] _skillInventories;
    private readonly Dictionary<string, CharacterInstanceProfile>[] _characterProfiles;
    private readonly Dictionary<string, WeaponInstanceProfile>[] _weaponProfiles;
    internal sealed record ArmorProfileRegistration(ArmorDefinition Definition, ArmorInstanceProfile Profile);
    private readonly Dictionary<string, ArmorProfileRegistration>[] _armorProfiles;
    private readonly Dictionary<string, SkillDefinition> _skills;
    private readonly bool[] _locked = [false, false];
    private readonly PreparationProtocolDefinition _protocol;
    private PreparationNode _node;
    private long _revision;

    private PreparationSession(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition battlefield,
        PreparationProtocolDefinition protocol,
        PhaseGraphDefinition phaseGraph,
        TempoDefinition tempo,
        VisibilityDefinition visibility,
        RuleSetDefinition ruleSet,
        ICharacterDomainBackendFactory? backendFactory)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Ruleset is null
            || content.Ruleset.WeaponsPerUnit != SupportedWeaponsPerUnit
            || content.Ruleset.OrderSchedulerBudget <= 0)
        {
            throw new InvalidOperationException(
                "Preparation requires two weapon slots on each unit and a positive scheduler budget.");
        }

        _battlefield = battlefield ?? throw new ArgumentNullException(nameof(battlefield));
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        _phaseGraph = phaseGraph ?? throw new ArgumentNullException(nameof(phaseGraph));
        _tempo = tempo ?? throw new ArgumentNullException(nameof(tempo));
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _ruleSet = ruleSet ?? throw new ArgumentNullException(nameof(ruleSet));
        _node = _protocol.Initial;
        _seatCapacity =
        [
            battlefield.SeatCapacity(BattlefieldSide.Player0),
            battlefield.SeatCapacity(BattlefieldSide.Player1),
        ];
        if (_seatCapacity[0] < 1 || _seatCapacity[1] < 1)
        {
            throw new InvalidOperationException("Preparation requires at least one deployable seat per side on the battlefield.");
        }

        _seatUnitOffset = [0, _seatCapacity[0]];
        _maxSeatsPerSide = Math.Max(_seatCapacity[0], _seatCapacity[1]);

        _content = content;
        _backendFactory = backendFactory;
        Seed = seed;
        ContentHash = ContentPackV2Codec.ComputeHash(content);
        _roles = content.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _weapons = content.Weapons.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _armors = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
        _skills = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        _skillInventories =
        [
            SkillInventoryFactory.BuildFresh("seat:Player0", content.Skills),
            SkillInventoryFactory.BuildFresh("seat:Player1", content.Skills),
        ];
        _characterProfiles =
        [
            new Dictionary<string, CharacterInstanceProfile>(StringComparer.Ordinal),
            new Dictionary<string, CharacterInstanceProfile>(StringComparer.Ordinal),
        ];
        _weaponProfiles =
        [
            new Dictionary<string, WeaponInstanceProfile>(StringComparer.Ordinal),
            new Dictionary<string, WeaponInstanceProfile>(StringComparer.Ordinal),
        ];
        _armorProfiles =
        [
            new Dictionary<string, ArmorProfileRegistration>(StringComparer.Ordinal),
            new Dictionary<string, ArmorProfileRegistration>(StringComparer.Ordinal),
        ];
        _compositions =
        [
            new Dictionary<string, Composition>(StringComparer.Ordinal),
            new Dictionary<string, Composition>(StringComparer.Ordinal),
        ];
        _deployments =
        [
            new string?[_seatCapacity[0]],
            new string?[_seatCapacity[1]],
        ];
        _positions =
        [
            new int?[_seatCapacity[0]],
            new int?[_seatCapacity[1]],
        ];
    }

    public static PreparationSession Create(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition? battlefield = null,
        PreparationProtocolDefinition? protocol = null,
        PhaseGraphDefinition? phaseGraph = null,
        TempoDefinition? tempo = null,
        VisibilityDefinition? visibility = null,
        RuleSetDefinition? ruleSet = null,
        ICharacterDomainBackendFactory? backendFactory = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Pack is null
            || content.Roles is null
            || content.Weapons is null
            || content.Skills is null)
        {
            throw new InvalidOperationException("Content pack is incomplete for preparation.");
        }

        // Preparation owns a stable content snapshot. Callers may continue editing
        // their source document, but those edits must not change this session's
        // preview, compiled setup, or the ContentHash captured at construction.
        content = ContentPackV2Codec.FreezeSnapshot(content);

        foreach (var role in content.Roles)
        {
            // World 为 null 是合法角色形态（未启用资源系统）；只有 World 存在时，
            // 才要求其数据足以构建内嵌资源域。
            if (role?.World is { } world
                && (world.Producer is null || world.Workbench is null))
            {
                throw new InvalidOperationException($"Role '{role.Id}' has an incomplete embedded resource-world construct.");
            }
        }

        if (content.Roles.Any(role => string.IsNullOrWhiteSpace(role.Id))
            || content.Roles.Select(role => role.Id).Distinct(StringComparer.Ordinal).Count() != content.Roles.Count)
        {
            throw new InvalidOperationException("Each role must have a unique non-empty id.");
        }

        var field = battlefield ?? BattlefieldDefinition.Linear(content.Ruleset.CellsPerSide);
        return new PreparationSession(
            content,
            seed,
            field,
            protocol ?? PreparationProtocolDefinition.Standard,
            phaseGraph ?? PhaseGraphDefinition.Standard,
            tempo ?? TempoDefinition.Standard,
            visibility ?? VisibilityDefinition.Standard,
            ruleSet ?? RuleSetDefinition.Standard,
            backendFactory);
    }

    public string ContentHash { get; }

    public ulong Seed { get; }

    public ContentRuleset Ruleset => _content.Ruleset;

    public PreparationStage Stage => (PreparationStage)(int)_node;

    public PreparationProtocolDefinition Protocol => _protocol;

    public PlayerSide? InitialActingSeat =>
        _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer0)
            ? PlayerSide.Player0
            : _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer1)
                ? PlayerSide.Player1
                : null;
    public BattlefieldDefinition Battlefield => _battlefield;
    public PhaseGraphDefinition PhaseGraph => _phaseGraph;
    public TempoDefinition Tempo => _tempo;
    public VisibilityDefinition Visibility => _visibility;
    public RuleSetDefinition RuleSet => _ruleSet;

    private bool IsConsumed => _protocol.Allows(_node, PreparationCapability.Consumed);
    private bool IsRevealed => _protocol.Allows(_node, PreparationCapability.Reveal);
    private bool IsDrafting => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        || _protocol.Allows(_node, PreparationCapability.DraftPlayer1);
    private PlayerSide? DraftingSeat => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        ? PlayerSide.Player0
        : _protocol.Allows(_node, PreparationCapability.DraftPlayer1)
            ? PlayerSide.Player1
            : null;

    public long Revision => _revision;

    /// <summary>当 Host 修改库存数据时，推进乐观并发控制令牌。</summary>
    public void AdvanceRevisionForExternalMutation() => _revision++;

    /// <summary>返回席位拥有的库存（G4：已移除无意义的角色上下文兼容重载）。</summary>
    public SkillLibrary GetSkillInventory(PlayerSide seat) => _skillInventories[SeatIndex(seat)];

}
