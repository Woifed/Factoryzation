using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Factoryzation.Common.Math;

public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>
{
    public const int FractionalBits = 32;
    public const long One = 1L << FractionalBits;
    private const long HalfOne = One >> 1;
    private const decimal DecimalOne = (decimal)One;

    public readonly long Raw;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Fix64(long raw) => Raw = raw;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromRaw(long raw) => new(raw);

    public static readonly Fix64 Zero = new(0);
    public static readonly Fix64 OneValue = new(One);
    public static readonly Fix64 Half = new(HalfOne);
    public static readonly Fix64 MinValue = new(long.MinValue);
    public static readonly Fix64 MaxValue = new(long.MaxValue);
    public static readonly Fix64 Pi = new(13493037705L);
    public static readonly Fix64 TwoPi = new(26986075409L);
    public static readonly Fix64 PiOver2 = new(6746518852L);
    public static readonly Fix64 Deg2Rad = new(74961321L);
    public static readonly Fix64 Rad2Deg = new(246083499208L);
    public static readonly Fix64 Epsilon = new(1L);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromInt(int value) => new((long)value << FractionalBits);

    public static Fix64 FromFloat(float value) => new((long)(value * (float)One));

    public static Fix64 FromDouble(double value) => new((long)(value * (double)One));

    public static Fix64 FromDecimal(decimal value) => new((long)(value * DecimalOne));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ToInt() => (int)(Raw >> FractionalBits);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ToFloat() => (float)Raw / (float)One;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double ToDouble() => (double)Raw / (double)One;

    public decimal ToDecimal() => (decimal)Raw / DecimalOne;

    public static explicit operator Fix64(int value) => FromInt(value);
    public static explicit operator Fix64(float value) => FromFloat(value);
    public static explicit operator Fix64(double value) => FromDouble(value);
    public static explicit operator int(Fix64 value) => value.ToInt();
    public static explicit operator float(Fix64 value) => value.ToFloat();
    public static explicit operator double(Fix64 value) => value.ToDouble();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 operator +(Fix64 a, Fix64 b) => new(a.Raw + b.Raw);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 operator -(Fix64 a, Fix64 b) => new(a.Raw - b.Raw);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 operator -(Fix64 a) => new(-a.Raw);

    public static Fix64 operator *(Fix64 a, Fix64 b)
    {
        long ah = a.Raw >> FractionalBits;
        ulong al = (ulong)(a.Raw & 0xFFFFFFFFL);
        long bh = b.Raw >> FractionalBits;
        ulong bl = (ulong)(b.Raw & 0xFFFFFFFFL);

        long hh = ah * bh;
        long hl = ah * (long)bl;
        long lh = (long)al * bh;
        ulong ll = al * bl;

        long result = (hh << FractionalBits)
            + hl
            + lh
            + (long)(ll >> FractionalBits);

        return new Fix64(result);
    }

    public static Fix64 operator /(Fix64 a, Fix64 b)
    {
        if (b.Raw == 0)
            throw new DivideByZeroException();

        bool negative = (a.Raw < 0) ^ (b.Raw < 0);
        ulong dividend = (ulong)(a.Raw < 0 ? -a.Raw : a.Raw);
        ulong divisor = (ulong)(b.Raw < 0 ? -b.Raw : b.Raw);

        ulong quotient = 0;
        ulong remainder = dividend % divisor;
        quotient = (dividend / divisor) << FractionalBits;

        for (int i = 0; i < FractionalBits && remainder != 0; i++)
        {
            remainder <<= 1;
            quotient |= (remainder / divisor) << (FractionalBits - 1 - i);
            remainder %= divisor;
        }

        long signed = (long)quotient;
        return new Fix64(negative ? -signed : signed);
    }

    public static Fix64 operator %(Fix64 a, Fix64 b) => new(a.Raw % b.Raw);

    public static bool operator ==(Fix64 a, Fix64 b) => a.Raw == b.Raw;
    public static bool operator !=(Fix64 a, Fix64 b) => a.Raw != b.Raw;
    public static bool operator <(Fix64 a, Fix64 b) => a.Raw < b.Raw;
    public static bool operator >(Fix64 a, Fix64 b) => a.Raw > b.Raw;
    public static bool operator <=(Fix64 a, Fix64 b) => a.Raw <= b.Raw;
    public static bool operator >=(Fix64 a, Fix64 b) => a.Raw >= b.Raw;

    public bool Equals(Fix64 other) => Raw == other.Raw;
    public override bool Equals(object? obj) => obj is Fix64 f && Raw == f.Raw;
    public int CompareTo(Fix64 other) => Raw.CompareTo(other.Raw);
    public override int GetHashCode() => Raw.GetHashCode();
    public override string ToString() => ToDouble().ToString(CultureInfo.InvariantCulture);
}
