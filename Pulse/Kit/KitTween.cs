using System;
using UnityEngine;

namespace Pulse.Kit;

internal sealed class KitTween
{
    public KitNode Node = null!;
    public KitChannel Channel;
    public Vector4 From, To;
    public KitTiming Timing;
    public float Elapsed;
    public int Cycle;
    public Action? Done;
    public bool Finished;

    public bool Step(float dt)
    {
        Elapsed += dt * 1000f;
        if (Elapsed < Timing.Delay) return false;
        var t = Timing.Duration <= 0 ? 1 : Mathf.Clamp01((Elapsed - Timing.Delay) / Timing.Duration);
        var forward = !Timing.Yoyo || Cycle % 2 == 0;
        var e = Timing.Ease(forward ? t : 1 - t);
        Node.WriteChannel(Channel, From + (To - From) * e);
        if (t < 1) return false;
        if (Timing.Repeat < 0 || Cycle < Timing.Repeat)
        {
            Cycle++;
            Elapsed = Timing.Delay;
            return false;
        }
        return true;
    }
}
