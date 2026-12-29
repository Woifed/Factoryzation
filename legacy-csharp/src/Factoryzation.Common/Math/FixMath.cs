using System.Runtime.CompilerServices;

namespace Factoryzation.Common.Math;

public static class FixMath
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Abs(Fix64 v) => v.Raw < 0 ? Fix64.FromRaw(-v.Raw) : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Sign(Fix64 v) => v.Raw < 0 ? -1 : (v.Raw > 0 ? 1 : 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Min(Fix64 a, Fix64 b) => a.Raw < b.Raw ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Max(Fix64 a, Fix64 b) => a.Raw > b.Raw ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Clamp(Fix64 v, Fix64 min, Fix64 max)
        => v.Raw < min.Raw ? min : (v.Raw > max.Raw ? max : v);

    public static Fix64 Floor(Fix64 v)
        => Fix64.FromRaw(v.Raw & ~(Fix64.One - 1));

    public static Fix64 Ceil(Fix64 v)
    {
        long frac = v.Raw & (Fix64.One - 1);
        long floor = v.Raw & ~(Fix64.One - 1);
        return frac == 0 ? v : Fix64.FromRaw(floor + Fix64.One);
    }

    public static Fix64 Round(Fix64 v)
    {
        long frac = v.Raw & (Fix64.One - 1);
        long floor = v.Raw & ~(Fix64.One - 1);
        if (frac < (Fix64.One >> 1)) return Fix64.FromRaw(floor);
        if (frac > (Fix64.One >> 1)) return Fix64.FromRaw(floor + Fix64.One);
        return Fix64.FromRaw((floor & Fix64.One) == 0 ? floor : floor + Fix64.One);
    }

    public static Fix64 Lerp(Fix64 a, Fix64 b, Fix64 t)
    {
        t = Clamp(t, Fix64.Zero, Fix64.OneValue);
        return a + (b - a) * t;
    }

    public static Fix64 Sqrt(Fix64 v)
    {
        if (v.Raw < 0)
            throw new System.ArgumentOutOfRangeException(nameof(v), "Sqrt of negative number");
        if (v.Raw == 0)
            return Fix64.Zero;

        ulong remainder = (ulong)v.Raw;
        ulong result = 0;
        ulong bit = 1UL << 62;

        while (bit > remainder)
            bit >>= 2;

        for (int i = 0; i < 2; i++)
        {
            while (bit != 0)
            {
                if (remainder >= result + bit)
                {
                    remainder -= result + bit;
                    result = (result >> 1) + bit;
                }
                else
                {
                    result >>= 1;
                }
                bit >>= 2;
            }

            if (i == 0)
            {
                if (remainder > 0xFFFFFFFFUL)
                {
                    remainder -= result;
                    remainder = (remainder << 32) - 0x80000000UL;
                    result = (result << 32) + 0x80000000UL;
                }
                else
                {
                    remainder <<= 32;
                    result <<= 32;
                }
                bit = 1UL << 30;
            }
        }

        return Fix64.FromRaw((long)result);
    }

    private const int LutSize = 4096;
    private static readonly Fix64[] SinLut = BuildSinLut();

    private static Fix64[] BuildSinLut()
    {
        var lut = new Fix64[LutSize + 1];
        for (int i = 0; i <= LutSize; i++)
        {
            double angle = i * (System.Math.PI * 0.5) / LutSize;
            lut[i] = Fix64.FromDouble(System.Math.Sin(angle));
        }
        return lut;
    }

    public static Fix64 Sin(Fix64 radians)
    {
        long raw = radians.Raw % Fix64.TwoPi.Raw;
        if (raw < 0) raw += Fix64.TwoPi.Raw;

        bool negate = false;
        if (raw >= Fix64.Pi.Raw)
        {
            raw -= Fix64.Pi.Raw;
            negate = true;
        }
        if (raw >= Fix64.PiOver2.Raw)
            raw = Fix64.Pi.Raw - raw;

        long scaled = ((raw << 20) / Fix64.PiOver2.Raw) * LutSize;
        long lutIndex = scaled >> 20;
        if (lutIndex > LutSize) lutIndex = LutSize;

        Fix64 a = SinLut[lutIndex];
        Fix64 result;
        if (lutIndex >= LutSize)
        {
            result = a;
        }
        else
        {
            Fix64 b = SinLut[lutIndex + 1];
            long fracBits = scaled & ((1L << 20) - 1);
            Fix64 t = Fix64.FromRaw(fracBits << (Fix64.FractionalBits - 20));
            result = a + (b - a) * t;
        }

        return negate ? -result : result;
    }

    public static Fix64 Cos(Fix64 radians) => Sin(radians + Fix64.PiOver2);

    public static Fix64 Tan(Fix64 radians) => Sin(radians) / Cos(radians);

    private static readonly Fix64 AtanCoef = Fix64.FromDouble(0.28);

    public static Fix64 Atan2(Fix64 y, Fix64 x)
    {
        if (x.Raw == 0)
        {
            if (y.Raw > 0) return Fix64.PiOver2;
            if (y.Raw < 0) return -Fix64.PiOver2;
            return Fix64.Zero;
        }

        Fix64 atan;
        Fix64 absY = Abs(y);

        if (x.Raw > 0)
        {
            Fix64 ratio = (x - absY) / (x + absY);
            atan = Fix64.FromDouble(0.7853981633974483)
                - Fix64.FromDouble(0.7853981633974483) * ratio
                + AtanCoef * ratio * (Fix64.OneValue - Abs(ratio));
        }
        else
        {
            Fix64 ratio = (x + absY) / (absY - x);
            atan = Fix64.FromDouble(2.356194490192345)
                - Fix64.FromDouble(0.7853981633974483) * ratio
                + AtanCoef * ratio * (Fix64.OneValue - Abs(ratio));
        }

        return y.Raw < 0 ? -atan : atan;
    }
}
