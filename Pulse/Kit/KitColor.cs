using System;
using UnityEngine;

namespace Pulse.Kit;

internal static class KitColor
{
    public static Vector4 Parse(object? value, string key)
    {
        switch (value)
        {
            case string s when ColorUtility.TryParseHtmlString(s, out var c):
                return c;
            case object[] { Length: 3 or 4 } a:
                return new Vector4(KitNode.Number(a[0], key, 0), KitNode.Number(a[1], key, 0), KitNode.Number(a[2], key, 0), a.Length == 4 ? KitNode.Number(a[3], key, 0) : 1);
        }
        throw new ArgumentException($"\"{key}\" must be a color like \"#ff8800\", \"#ff880080\", \"white\" or [r, g, b, a]");
    }
}
