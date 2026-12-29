use std::sync::LazyLock;

use super::fix64::Fix64;

const LUT_SIZE: i32 = 4096;

static SIN_LUT: LazyLock<Vec<Fix64>> = LazyLock::new(|| {
    let mut lut = Vec::with_capacity(LUT_SIZE as usize + 1);
    for i in 0..=LUT_SIZE {
        let angle = (i as f64) * (std::f64::consts::PI * 0.5) / LUT_SIZE as f64;
        lut.push(Fix64::from_double(angle.sin()));
    }
    lut
});

pub fn abs(v: Fix64) -> Fix64 {
    if v.raw < 0 {
        Fix64::from_raw(v.raw.wrapping_neg())
    } else {
        v
    }
}

pub fn sign(v: Fix64) -> i32 {
    if v.raw < 0 {
        -1
    } else if v.raw > 0 {
        1
    } else {
        0
    }
}

pub fn min(a: Fix64, b: Fix64) -> Fix64 {
    if a.raw < b.raw { a } else { b }
}

pub fn max(a: Fix64, b: Fix64) -> Fix64 {
    if a.raw > b.raw { a } else { b }
}

pub fn clamp(v: Fix64, min: Fix64, max: Fix64) -> Fix64 {
    if v.raw < min.raw {
        min
    } else if v.raw > max.raw {
        max
    } else {
        v
    }
}

pub fn floor(v: Fix64) -> Fix64 {
    Fix64::from_raw(v.raw & !(Fix64::ONE - 1))
}

pub fn ceil(v: Fix64) -> Fix64 {
    let frac = v.raw & (Fix64::ONE - 1);
    let floor = v.raw & !(Fix64::ONE - 1);
    if frac == 0 {
        v
    } else {
        Fix64::from_raw(floor.wrapping_add(Fix64::ONE))
    }
}

pub fn round(v: Fix64) -> Fix64 {
    let frac = v.raw & (Fix64::ONE - 1);
    let floor = v.raw & !(Fix64::ONE - 1);
    if frac < (Fix64::ONE >> 1) {
        Fix64::from_raw(floor)
    } else if frac > (Fix64::ONE >> 1) {
        Fix64::from_raw(floor.wrapping_add(Fix64::ONE))
    } else {
        Fix64::from_raw(if floor & Fix64::ONE == 0 { floor } else { floor.wrapping_add(Fix64::ONE) })
    }
}

pub fn lerp(a: Fix64, b: Fix64, t: Fix64) -> Fix64 {
    let t = clamp(t, Fix64::ZERO, Fix64::ONE_VALUE);
    a + (b - a) * t
}

pub fn sqrt(v: Fix64) -> Fix64 {
    if v.raw < 0 {
        panic!("Sqrt of negative number");
    }
    if v.raw == 0 {
        return Fix64::ZERO;
    }

    let mut remainder = v.raw as u64;
    let mut result: u64 = 0;
    let mut bit: u64 = 1 << 62;

    while bit > remainder {
        bit >>= 2;
    }

    for i in 0..2 {
        while bit != 0 {
            if remainder >= result.wrapping_add(bit) {
                remainder -= result.wrapping_add(bit);
                result = (result >> 1).wrapping_add(bit);
            } else {
                result >>= 1;
            }
            bit >>= 2;
        }

        if i == 0 {
            if remainder > 0xFFFF_FFFF {
                remainder -= result;
                remainder = remainder.wrapping_shl(32).wrapping_sub(0x8000_0000);
                result = result.wrapping_shl(32).wrapping_add(0x8000_0000);
            } else {
                remainder <<= 32;
                result <<= 32;
            }
            bit = 1 << 30;
        }
    }

    Fix64::from_raw(result as i64)
}

pub fn sin(radians: Fix64) -> Fix64 {
    let mut raw = radians.raw.wrapping_rem(Fix64::TWO_PI.raw);
    if raw < 0 {
        raw += Fix64::TWO_PI.raw;
    }

    let mut negate = false;
    if raw >= Fix64::PI.raw {
        raw -= Fix64::PI.raw;
        negate = true;
    }
    if raw >= Fix64::PI_OVER_2.raw {
        raw = Fix64::PI.raw - raw;
    }

    let scaled = ((raw << 20) / Fix64::PI_OVER_2.raw) * LUT_SIZE as i64;
    let mut lut_index = scaled >> 20;
    if lut_index > LUT_SIZE as i64 {
        lut_index = LUT_SIZE as i64;
    }

    let a = SIN_LUT[lut_index as usize];
    let result;
    if lut_index >= LUT_SIZE as i64 {
        result = a;
    } else {
        let b = SIN_LUT[(lut_index + 1) as usize];
        let frac_bits = scaled & ((1 << 20) - 1);
        let t = Fix64::from_raw(frac_bits << (Fix64::FRACTIONAL_BITS - 20));
        result = a + (b - a) * t;
    }

    if negate {
        Fix64::from_raw(result.raw.wrapping_neg())
    } else {
        result
    }
}

pub fn cos(radians: Fix64) -> Fix64 {
    sin(radians + Fix64::PI_OVER_2)
}

pub fn tan(radians: Fix64) -> Fix64 {
    sin(radians) / cos(radians)
}

pub fn atan2(y: Fix64, x: Fix64) -> Fix64 {
    if x.raw == 0 {
        if y.raw > 0 {
            return Fix64::PI_OVER_2;
        }
        if y.raw < 0 {
            return Fix64::from_raw(Fix64::PI_OVER_2.raw.wrapping_neg());
        }
        return Fix64::ZERO;
    }

    let atan;
    let abs_y = abs(y);
    let coef = Fix64::from_double(0.28);

    if x.raw > 0 {
        let ratio = (x - abs_y) / (x + abs_y);
        let c = Fix64::from_double(0.7853981633974483);
        atan = c - c * ratio + coef * ratio * (Fix64::ONE_VALUE - abs(ratio));
    } else {
        let ratio = (x + abs_y) / (abs_y - x);
        let c = Fix64::from_double(2.356194490192345);
        let c2 = Fix64::from_double(0.7853981633974483);
        atan = c - c2 * ratio + coef * ratio * (Fix64::ONE_VALUE - abs(ratio));
    }

    if y.raw < 0 {
        Fix64::from_raw(atan.raw.wrapping_neg())
    } else {
        atan
    }
}