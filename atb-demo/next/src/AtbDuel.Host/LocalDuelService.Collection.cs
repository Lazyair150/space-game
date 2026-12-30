using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;
public sealed partial class LocalDuelService
{
// 角色个体与装备库存写命令：委托 UseCases 并与转录同步。

    public HostWriteResponse CreateCharacter(HostCharacterCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.CreateCharacter(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }

    public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.UpdateCharacterProfile(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }

    public HostWriteResponse CreateWeaponInstance(HostWeaponInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateWeaponInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.UpdateWeaponProfile(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteWeaponInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse CreateArmorInstance(HostArmorInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateArmorInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse UpdateArmorProfile(HostArmorProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.UpdateArmorProfile(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse DeleteArmorInstance(HostArmorInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteArmorInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse CreateSkillInstance(HostSkillInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateSkillInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot, _content.Document.Skills);
    }

    public HostWriteResponse DeleteSkillInstance(HostSkillInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteSkillInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }


    public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.TransferCharacter(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }
}
