using System;

namespace Pulse.Kit;

internal struct KitTiming
{
    public float Duration;
    public float Delay;
    public Func<float, float> Ease;
    public int Repeat;
    public bool Yoyo;

    public static KitTiming Default(float ms = 200) => new() { Duration = ms, Ease = KitEasing.OutCubic };
}
