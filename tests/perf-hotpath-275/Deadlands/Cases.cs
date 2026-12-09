using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class DeadlandsCases
{
    public static void Run()
    {
        var root = new GameObject();
        var archer = root.AddComponent<Archer>();
        archer._mover = root.AddComponent<Mover>();
        archer._animator = root.AddComponent<Animator>();
        var emptyMove = new object[] { null, archer._mover };
        NetworkBigBoss.AuthReads = 0;
        Check.Call(typeof(Mover_Update_DeadlandsSpeed_Patch), "Prefix", emptyMove);
        Check.Equal(false, ((PatchRoles_DeadlandsPowers.MoverBoost)emptyMove[0]).Applied, "empty table does not boost");
        int emptyReads = NetworkBigBoss.AuthReads;

        PatchRoles_DeadlandsPowers.Register(archer);
        archer.GameObjectReads = archer._animator.GameObjectReads = root.IdReads = 0;
        for (int i = 0; i < 160; i++) PatchRoles_DeadlandsPowers.Register(archer);
        int steadyReads = archer.GameObjectReads + archer._animator.GameObjectReads + root.IdReads;
        int registerShootReads = archer.ShootReads;
        archer.shoot = new Coatsink.Common.Haglet { started = true };
        Check.Equal(true, PatchRoles_DeadlandsPowers.IsShooting(archer), "shoot is first read on demand");
        archer.shoot = new Coatsink.Common.Haglet();
        Check.Equal(false, PatchRoles_DeadlandsPowers.IsShooting(archer), "same-frame shoot replacement is observed");
        archer.shoot = null;
        Check.Equal(false, PatchRoles_DeadlandsPowers.IsShooting(archer), "removed shoot cannot keep an old receipt");
        var knight = new GameObject().AddComponent<Knight>();
        knight.Style = PatchRoles_DeadlandsPowers.DeadlandsStyleIndex;
        archer._knight = knight; // joins after Archer.Update, before Mover.Update or its next Archer.Update
        var move = new object[] { null, archer._mover };
        Check.Call(typeof(Mover_Update_DeadlandsSpeed_Patch), "Prefix", move);
        var boost = (PatchRoles_DeadlandsPowers.MoverBoost)move[0];
        Check.Equal(true, boost.Applied, "first follow frame gets movement boost");
        Check.Call(typeof(Mover_Update_DeadlandsSpeed_Patch), "Finalizer", boost, null, archer._mover);
        Check.Equal(2f, archer._mover._goalSpeed, "temporary speed restored");

        Type send = typeof(AnimationSync_Trigger_DeadlandsAnim_Patch);
        int shoot = Animator.StringToHash("Shoot");
        Check.Call(send, "Prefix", archer._animator, shoot);
        Check.Equal(2f, archer._animator.speed, "first follow frame gets animation boost");
        PatchRoles_DeadlandsPowers.ByAnimatorGo.Clear();
        archer._animator.speed = 1f;
        Check.Call(typeof(Archer_SetAnimation_DeadlandsAnim_Patch), "Prefix", archer, shoot);
        Check.Equal(2f, archer._animator.speed, "native SetAnimation establishes independent ownership");
        root.IdReads = 0;
        int walk = Animator.StringToHash("Walk");
        var unboosted = new GameObject();
        var idle = unboosted.AddComponent<Animator>();
        Check.Call(send, "Prefix", idle, walk);
        Check.Reads("unboosted GO with a different observer tracked / component lookup", 0, unboosted.ComponentReads);
        archer._animator.FailSpeedWrite = true;
        Check.Call(send, "Prefix", archer._animator, walk);
        Check.Equal(2f, archer._animator.speed, "failed restore leaves original boost in effect");
        archer._animator.FailSpeedWrite = false;
        Check.Call(send, "Prefix", archer._animator, walk);
        Check.Equal(1f, archer._animator.speed, "walk retries the failed restore while animation index empty");
        root.ComponentReads = 0;
        Check.Call(send, "Prefix", archer._animator, walk);
        Check.Reads("restored GO / component lookup", 0, root.ComponentReads);
        Check.Reads("empty animation lookup / GetInstanceID", 0, root.IdReads);

        var oldMover = archer._mover;
        var oldAnimator = archer._animator;
        var replacement = new GameObject();
        archer._mover = replacement.AddComponent<Mover>();
        archer._animator = replacement.AddComponent<Animator>();
        PatchRoles_DeadlandsPowers.Register(archer);
        Check.Equal(false, PatchRoles_DeadlandsPowers.ByMover.ContainsKey(oldMover.Pointer), "replaced mover is unbound");
        Check.Call(send, "Prefix", oldAnimator, shoot);
        Check.Equal(1f, oldAnimator.speed, "old animator cannot obtain a boost");
        Check.Call(send, "Prefix", archer._animator, shoot);
        Check.Equal(2f, archer._animator.speed, "replacement animator inherits the current registration");
        var observerType = typeof(DeadlandsAnimObserver);
        var observer = replacement.GetComponent<DeadlandsAnimObserver>();
        var onDestroy = observerType.GetMethod("OnDestroy", Check.Instance);
        Check.Equal(true, onDestroy != null, "an independently destroyed observer must release its boost");
        onDestroy.Invoke(observer, null);
        replacement.Remove(observer);
        Check.Equal(1f, archer._animator.speed, "destroying the observer restores the live animator");
        replacement.ComponentReads = 0;
        Check.Call(send, "Prefix", archer._animator, walk);
        Check.Reads("destroyed observer / component lookup", 0, replacement.ComponentReads);
        Check.Call(send, "Prefix", archer._animator, shoot);
        PatchRoles_DeadlandsPowers.OnArcherDisabled(archer);
        Check.Equal(1f, archer._animator.speed, "disable restores a new boost after old observer destruction");
        Check.Equal(0, PatchRoles_DeadlandsPowers.ByMover.Count, "disable retires mover binding");
        Check.Equal(0, PatchRoles_DeadlandsPowers.ByAnimatorGo.Count, "disable retires animation binding");
        Check.Reads("161 ordinary registrations / shoot getter", 0, registerShootReads);
        Check.Reads("empty mover lookup / world authority", 0, emptyReads);
        Check.Reads("160 stable registrations / actor and animator gameObject + GetInstanceID", 0, steadyReads);
    }
}
