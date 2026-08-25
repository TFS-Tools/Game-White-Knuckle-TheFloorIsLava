// Heat-resistance pool; absorbs lava damage before player health is hit.

using UnityEngine;

namespace TheFloorIsLava;

/// <summary>Mod heat buffer; bar fill rises as stored heat accumulates.</summary>
internal sealed class HeatResistance
{
    public const float FullFill = 0.999f;
    public const float ReliefFillAfterHpTick = 0.95f;

    public float Current { get; private set; }
    public float Max { get; private set; }

    /// <summary>0 = cool/empty bar, 1 = saturated/full bar.</summary>
    public float Fill => Max > 0f ? Mathf.Clamp01(1f - Current / Max) : 0f;

    public bool IsBarFull => Fill >= FullFill;

    public void Reset(float max)
    {
        Max = max;
        Current = max;
    }

    /// <summary>Store incoming heat; reduces remaining buffer.</summary>
    public void Absorb(float amount)
    {
        if (amount <= 0f)
            return;
        Current = Mathf.Max(0f, Current - amount);
    }

    /// <summary>Cool stored heat (fanning / regen); restores buffer capacity.</summary>
    public void Dissipate(float amount)
    {
        if (amount <= 0f)
            return;
        Current = Mathf.Min(Max, Current + amount);
    }

    /// <summary>Set bar fill directly (0 = empty, 1 = full).</summary>
    public void SetFill(float fill01)
    {
        fill01 = Mathf.Clamp01(fill01);
        Current = Mathf.Clamp(Max * (1f - fill01), 0f, Max);
    }
}
