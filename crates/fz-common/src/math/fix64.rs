use std::fmt;
use std::ops::{Add, Div, Mul, Neg, Rem, Sub};

#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Debug)]
pub struct Fix64 {
    pub raw: i64,
}

impl Fix64 {
    pub const FRACTIONAL_BITS: i32 = 32;
    pub const ONE: i64 = 1 << Self::FRACTIONAL_BITS;

    pub const ZERO: Self = Self { raw: 0 };
    pub const ONE_VALUE: Self = Self { raw: Self::ONE };
    pub const HALF: Self = Self { raw: Self::ONE >> 1 };
    pub const MIN_VALUE: Self = Self { raw: i64::MIN };
    pub const MAX_VALUE: Self = Self { raw: i64::MAX };
    pub const PI: Self = Self { raw: 13493037705 };
    pub const TWO_PI: Self = Self { raw: 26986075409 };
    pub const PI_OVER_2: Self = Self { raw: 6746518852 };
    pub const DEG2RAD: Self = Self { raw: 74961321 };
    pub const RAD2DEG: Self = Self { raw: 246083499208 };
    pub const EPSILON: Self = Self { raw: 1 };

    pub const fn from_raw(raw: i64) -> Self {
        Self { raw }
    }

    pub fn from_int(value: i32) -> Self {
        Self { raw: (value as i64) << Self::FRACTIONAL_BITS }
    }

    pub fn from_float(value: f32) -> Self {
        Self { raw: (value * (Self::ONE as f32)) as i64 }
    }

    pub fn from_double(value: f64) -> Self {
        Self { raw: (value * (Self::ONE as f64)) as i64 }
    }

    pub fn from_decimal(value: f64) -> Self {
        Self { raw: (value * (Self::ONE as f64)) as i64 }
    }

    pub fn to_int(self) -> i32 {
        (self.raw >> Self::FRACTIONAL_BITS) as i32
    }

    pub fn to_float(self) -> f32 {
        self.raw as f32 / (Self::ONE as f32)
    }

    pub fn to_double(self) -> f64 {
        self.raw as f64 / (Self::ONE as f64)
    }

    pub fn to_decimal(self) -> f64 {
        self.raw as f64 / (Self::ONE as f64)
    }
}

impl Add for Fix64 {
    type Output = Self;

    fn add(self, rhs: Self) -> Self {
        Self { raw: self.raw.wrapping_add(rhs.raw) }
    }
}

impl Sub for Fix64 {
    type Output = Self;

    fn sub(self, rhs: Self) -> Self {
        Self { raw: self.raw.wrapping_sub(rhs.raw) }
    }
}

impl Neg for Fix64 {
    type Output = Self;

    fn neg(self) -> Self {
        Self { raw: self.raw.wrapping_neg() }
    }
}

impl Mul for Fix64 {
    type Output = Self;

    fn mul(self, rhs: Self) -> Self {
        let ah = self.raw >> Self::FRACTIONAL_BITS;
        let al = self.raw & 0xFFFF_FFFF;
        let bh = rhs.raw >> Self::FRACTIONAL_BITS;
        let bl = rhs.raw & 0xFFFF_FFFF;

        let hh = ah.wrapping_mul(bh);
        let hl = ah.wrapping_mul(bl);
        let lh = al.wrapping_mul(bh);
        let ll = (al as u64).wrapping_mul(bl as u64);

        let result = (hh << Self::FRACTIONAL_BITS)
            .wrapping_add(hl)
            .wrapping_add(lh)
            .wrapping_add((ll >> Self::FRACTIONAL_BITS) as i64);

        Self { raw: result }
    }
}

impl Div for Fix64 {
    type Output = Self;

    fn div(self, rhs: Self) -> Self {
        assert_ne!(rhs.raw, 0, "divide by zero");

        let negative = (self.raw < 0) ^ (rhs.raw < 0);
        let dividend = if self.raw < 0 { self.raw.wrapping_neg() as u64 } else { self.raw as u64 };
        let divisor = if rhs.raw < 0 { rhs.raw.wrapping_neg() as u64 } else { rhs.raw as u64 };

        let mut remainder = dividend % divisor;
        let mut quotient = (dividend / divisor) << Self::FRACTIONAL_BITS;

        let mut i = 0;
        while i < Self::FRACTIONAL_BITS && remainder != 0 {
            remainder <<= 1;
            quotient |= (remainder / divisor) << (Self::FRACTIONAL_BITS - 1 - i);
            remainder %= divisor;
            i += 1;
        }

        let signed = quotient as i64;
        Self { raw: if negative { signed.wrapping_neg() } else { signed } }
    }
}

impl Rem for Fix64 {
    type Output = Self;

    fn rem(self, rhs: Self) -> Self {
        Self { raw: self.raw.wrapping_rem(rhs.raw) }
    }
}

impl fmt::Display for Fix64 {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}", self.to_double())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn int_roundtrip() {
        assert_eq!(Fix64::from_int(42).to_int(), 42);
        assert_eq!(Fix64::from_int(-42).to_int(), -42);
    }

    #[test]
    fn one_plus_one() {
        assert_eq!(Fix64::ONE_VALUE + Fix64::ONE_VALUE, Fix64::from_int(2));
    }

    #[test]
    fn mul_precision() {
        let a = Fix64::from_double(1.5);
        let b = Fix64::from_double(2.25);
        assert_eq!(a * b, Fix64::from_double(3.375));
    }

    #[test]
    fn div_precision() {
        let a = Fix64::from_double(10.0);
        let b = Fix64::from_double(4.0);
        assert_eq!(a / b, Fix64::from_double(2.5));
    }

    #[test]
    fn div_negative() {
        let a = Fix64::from_double(-10.0);
        let b = Fix64::from_double(4.0);
        assert_eq!(a / b, Fix64::from_double(-2.5));
    }

    #[test]
    fn rem_fix() {
        let a = Fix64::from_double(7.0);
        let b = Fix64::from_double(2.0);
        assert_eq!(a % b, Fix64::from_double(1.0));
    }

    #[test]
    fn constants() {
        assert_eq!(Fix64::PI.to_double().floor(), 3.0);
        assert!(Fix64::PI < Fix64::TWO_PI);
        assert_eq!(Fix64::HALF.to_double(), 0.5);
    }
}