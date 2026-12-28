using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Detached rollback point for one preparation aggregate. The token is bound to
/// the session that created it and restores every mutable preparation field,
/// including registrations and the optimistic revision.
/// </summary>
public sealed partial class PreparationSession
{
    public sealed class Checkpoint
    {
        internal readonly PreparationSession _owner;
        internal readonly Dictionary<string, Composition>[] _compositions;
        internal readonly string?[][] _deployments;
        internal readonly int?[][] _positions;
        internal readonly SkillLibrary[] _skillInventories;
        internal readonly Dictionary<string, CharacterInstanceProfile>[] _characterProfiles;
        internal readonly Dictionary<string, WeaponInstanceProfile>[] _weaponProfiles;
        internal readonly Dictionary<string, ArmorProfileRegistration>[] _armorProfiles;
        internal readonly bool[] _locked;
        internal readonly PreparationNode _node;
        internal readonly long _revision;

        internal Checkpoint(PreparationSession owner)
        {
            _owner = owner;
            _compositions = owner._compositions.Select(items => items.ToDictionary(
                pair => pair.Key, pair => CloneComposition(pair.Value), StringComparer.Ordinal)).ToArray();
            _deployments = owner._deployments.Select(items => (string?[])items.Clone()).ToArray();
            _positions = owner._positions.Select(items => (int?[])items.Clone()).ToArray();
            _skillInventories = (SkillLibrary[])owner._skillInventories.Clone();
            _characterProfiles = owner._characterProfiles.Select(items =>
                new Dictionary<string, CharacterInstanceProfile>(items, StringComparer.Ordinal)).ToArray();
            _weaponProfiles = owner._weaponProfiles.Select(items =>
                new Dictionary<string, WeaponInstanceProfile>(items, StringComparer.Ordinal)).ToArray();
            _armorProfiles = owner._armorProfiles.Select(items =>
                new Dictionary<string, ArmorProfileRegistration>(items, StringComparer.Ordinal)).ToArray();
            _locked = (bool[])owner._locked.Clone();
            _node = owner._node;
            _revision = owner._revision;
        }

        private static Composition CloneComposition(Composition value)
            => value with
            {
                Producers = value.Producers.ToArray(),
                Workbenches = value.Workbenches.ToArray(),
                CharacterSkillInstanceIds = value.CharacterSkillInstanceIds.ToArray(),
                CurrentWeaponSkillInstanceIds = value.CurrentWeaponSkillInstanceIds.ToArray(),
                ReserveWeaponSkillInstanceIds = value.ReserveWeaponSkillInstanceIds.ToArray(),
                ArmorIds = value.ArmorIds.ToArray(),
                ArmorInstanceIds = value.ArmorInstanceIds.ToArray(),
            };
    }

    /// <summary>Captures all mutable state before a multi-layer preparation command.</summary>
    public Checkpoint CaptureCheckpoint() => new(this);

    /// <summary>
    /// Restores a checkpoint created by this session. Host callers must hold the
    /// duel aggregate lock from capture through commit or restore so no observer
    /// can see the temporary revision or composition.
    /// </summary>
    public void RestoreCheckpoint(Checkpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (!ReferenceEquals(checkpoint._owner, this))
            throw new ArgumentException("A preparation checkpoint belongs to a different session.", nameof(checkpoint));

        for (var seat = 0; seat < 2; seat++)
        {
            _compositions[seat].Clear();
            foreach (var pair in checkpoint._compositions[seat])
                _compositions[seat].Add(pair.Key, pair.Value);
            Array.Copy(checkpoint._deployments[seat], _deployments[seat], _deployments[seat].Length);
            Array.Copy(checkpoint._positions[seat], _positions[seat], _positions[seat].Length);
            _skillInventories[seat] = checkpoint._skillInventories[seat];

            _characterProfiles[seat].Clear();
            foreach (var pair in checkpoint._characterProfiles[seat])
                _characterProfiles[seat].Add(pair.Key, pair.Value);
            _weaponProfiles[seat].Clear();
            foreach (var pair in checkpoint._weaponProfiles[seat])
                _weaponProfiles[seat].Add(pair.Key, pair.Value);
            _armorProfiles[seat].Clear();
            foreach (var pair in checkpoint._armorProfiles[seat])
                _armorProfiles[seat].Add(pair.Key, pair.Value);
            _locked[seat] = checkpoint._locked[seat];
        }

        _node = checkpoint._node;
        _revision = checkpoint._revision;
    }
}
