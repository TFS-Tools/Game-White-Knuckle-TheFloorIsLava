// Grip isolation and regeneration while the player stands on lava.

using UnityEngine;

namespace TheFloorIsLava;

/// <summary>Enables infinite stamina on lava entry and restores the prior flag on exit.</summary>
internal sealed class Grip
{
    private bool _savedInfinite;
    private bool _applied;

    /// <summary>Block vanilla grip drain paths by enabling infinite stamina.</summary>
    public void Enter(ENT_Player player)
    {
        if (_applied)
            return;
        _savedInfinite = GameRefs.GetInfiniteStamina(player);
        GameRefs.SetInfiniteStamina(player, true);
        _applied = true;
    }

    /// <summary>Restore the stamina flag saved at lava entry.</summary>
    public void Exit(ENT_Player player)
    {
        if (!_applied)
            return;
        GameRefs.SetInfiniteStamina(player, _savedInfinite);
        _applied = false;
    }

    /// <summary>Add grip to both hands each physics tick while on lava.</summary>
    public void Regen(ENT_Player player, float dt, float perSecond) =>
        GameRefs.AddGripToAllHands(player, perSecond * dt);
}
