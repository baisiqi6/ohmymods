using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal sealed class EnemyHealthPolicy
{
    internal const int MaxTrackedEntities = 4096;
    private readonly Dictionary<int, int> _oddCarry = new();

    internal readonly struct DamageDecision
    {
        internal int AppliedDamage { get; }
        internal bool ShouldFlash { get; }
        internal bool Halved { get; }

        internal DamageDecision(int appliedDamage, bool shouldFlash, bool halved)
        {
            AppliedDamage = appliedDamage;
            ShouldFlash = shouldFlash;
            Halved = halved;
        }
    }

    internal DamageDecision ApplyDamage(int entityId, int incomingDamage, bool isFatalBypass, bool isSelfDamage)
    {
        if (incomingDamage <= 0 || isFatalBypass || isSelfDamage)
            return new DamageDecision(incomingDamage, shouldFlash: false, halved: false);

        _oddCarry.TryGetValue(entityId, out int carry);
        long total = (long)incomingDamage + carry;
        int applied = (int)(total >> 1);
        int nextCarry = (int)(total & 1L);
        if (nextCarry != 0)
        {
            if (carry == 0 && _oddCarry.Count >= MaxTrackedEntities)
                _oddCarry.Clear();
            _oddCarry[entityId] = 1;
        }
        else if (carry != 0)
        {
            _oddCarry.Remove(entityId);
        }

        return new DamageDecision(applied, shouldFlash: applied == 0, halved: true);
    }

    internal void ResetEntity(int entityId) => _oddCarry.Remove(entityId);

    internal void ClearAll() => _oddCarry.Clear();

    internal int TrackedCount => _oddCarry.Count;
}
