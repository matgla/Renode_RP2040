/**
 * rp2350_dcp.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Numerics;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // One instance of the double coprocessor of RP2350. The names of the instructions are the ones of the datasheet and of the SDK.
    //
    // The datasheet does not describe rounding, the approximations and the contents of the registers after each instruction. They
    // are measured on RP2350 with tests/hardware/dcp_questions.
    //
    // A number is mantissa * 2^(exponent - 61) before it is normalised (the top bits of the mantissa are 01) and
    // mantissa * 2^(exponent - 62) afterwards (the top bit is 1). Zeros have the exponent -0x800 and infinities 0x800, so they
    // are ordered and added like other numbers. The lowest seven bits of the mantissa do not take part in calculations, all lost
    // bits are collected in bit 7.
    public class RP2350DoubleCoprocessor
    {
        public void Reset()
        {
            x = default(Number);
            y = default(Number);
            shift = 0;
            comparison = 0;
            engaged = false;
        }

        // CDP
        public bool TryExecute(uint opc1, uint crm, uint opc2)
        {
            switch (opc1 << 8 | crm << 4 | opc2)
            {
                case 0x000: // INIT
                    Reset();
                    return true;
                case 0x010: // ADD0
                    Compare();
                    break;
                case 0x110: // ADD1
                    Add(false);
                    break;
                case 0x111: // SUB1
                    Add(true);
                    break;
                case 0x210: // SQR0
                    HalveExponent();
                    break;
                case 0x820: // NORM
                    Normalise();
                    break;
                case 0x821: // NRDF
                    Normalise();
                    Round(SingleLowestBit);
                    break;
                case 0x801: // NRDD
                    Normalise();
                    Round(DoubleLowestBit);
                    break;
                case 0x802: // NTDC
                    Normalise();
                    // Negative numbers are below the integer that was added to them
                    Increase(x.Negative ? (1ul << DoubleLowestBit) - StickyBit : 0);
                    ChangeExponent(-IntegerExponent);
                    break;
                case 0x803: // NRDC
                    Normalise();
                    Round(DoubleLowestBit);
                    ChangeExponent(-IntegerExponent);
                    break;
                default:
                    return false;
            }
            engaged = true;
            return true;
        }

        // MCRR
        public bool TryWrite(uint opc1, uint crm, uint low, uint high)
        {
            var value = (ulong)high << 32 | low;
            switch (opc1 << 4 | crm)
            {
                case 0x00: // WXMD
                    x.Mantissa = value;
                    break;
                case 0x01: // WYMD
                    y.Mantissa = value;
                    break;
                case 0x02: // WEFD
                    x.Exponent = SignExtend(low);
                    shift = (int)(low >> 14) & 0x3f;
                    comparison = (low >> 20) & 0x3;
                    x.Flags = low >> 28;
                    y.Exponent = SignExtend(high);
                    y.Flags = high >> 28;
                    engaged = (low & EngagedBit) != 0;
                    return true;
                case 0x10: // WXUP
                    x = Number.FromDouble(value);
                    break;
                case 0x11: // WYUP
                    y = Number.FromDouble(value);
                    break;
                case 0x12: // WXYU
                    x = Number.FromSingle(low);
                    y = Number.FromSingle(high);
                    break;
                case 0x20: // WXMS
                    WriteResult(value | (value != 0 ? 1ul : 0), x.Exponent);
                    break;
                case 0x30: // WXMO
                    WriteResult(value | (x.Mantissa & 1), x.Exponent + y.Exponent + 3);
                    break;
                case 0x40: // WXDD
                    WriteResult(value, x.Exponent - y.Exponent + 4);
                    break;
                case 0x50: // WXDQ
                    WriteResult(value, x.Exponent);
                    break;
                case 0x60: // WXUC
                    y = IntegerOffset;
                    x = IntegerOffset;
                    x.Mantissa += (ulong)low << 10;
                    break;
                case 0x70: // WXIC
                    y = IntegerOffset;
                    x = IntegerOffset;
                    x.Mantissa += (ulong)((long)(int)low << 10);
                    break;
                case 0x80: // WXDC
                    x = Number.FromDouble(value);
                    y = IntegerOffset;
                    break;
                case 0x92: // WXFC
                    x = Number.FromSingle(low);
                    y = IntegerOffset;
                    break;
                case 0xa0: // WXFM
                    WriteResult(value, x.Exponent + y.Exponent + 3);
                    break;
                case 0xb0: // WXFD
                    WriteResult(value, x.Exponent - y.Exponent);
                    break;
                case 0xc0: // WXFQ
                    WriteResult(value, x.Exponent - 1);
                    break;
                default:
                    return false;
            }
            engaged = true;
            return true;
        }

        // MRC, and MRC2 with peek
        public bool TryRead(uint crm, uint opc2, bool peek, out uint value)
        {
            switch (crm << 4 | opc2)
            {
                case 0x00: // RXVD
                    value = x.Flags << 28 | Version;
                    break;
                case 0x01: // RCMP
                    value = (engaged ? 1u << 31 : 0) | ComparisonFlags() << 28;
                    break;
                case 0x20: // RDFA
                case 0x21: // RDFS
                case 0x22: // RDFM
                case 0x23: // RDFD
                case 0x24: // RDFQ
                case 0x25: // RDFG
                    value = (uint)Pack((Result)opc2, 23, 8);
                    break;
                case 0x30: // RDIC
                    value = (uint)ToInteger(int.MinValue, int.MaxValue);
                    break;
                case 0x31: // RDUC
                    value = (uint)ToInteger(uint.MinValue, uint.MaxValue);
                    break;
                default:
                    value = 0;
                    return false;
            }
            engaged &= peek;
            return true;
        }

        // MRRC, and MRRC2 with peek
        public bool TryRead(uint opc1, uint crm, bool peek, out uint low, out uint high)
        {
            var value = 0ul;
            var last = false;
            switch (crm)
            {
                case 0 when (opc1 & 1) != 0 && opc1 <= 11: // RDDA, RDDS, RDDM, RDDD, RDDQ, RDDG
                    value = Pack((Result)(opc1 >> 1), 52, 11);
                    last = true;
                    break;
                case 1 when opc1 == 1: // RXYH
                    value = (y.Mantissa & HighWord) | x.Mantissa >> 32;
                    break;
                case 1 when opc1 == 2: // RYMR, without the highest bit
                    value = ((y.Mantissa << 1) & HighWord) | Reciprocal(y.Mantissa);
                    break;
                case 1 when opc1 == 4: // RXMQ
                    value = (x.Mantissa & HighWord) | ReciprocalSquareRoot(x.Mantissa);
                    break;
                case 4: // RXMS
                    value = x.Mantissa >> (int)opc1;
                    break;
                case 5: // RYMS
                    value = y.Mantissa >> (int)opc1;
                    break;
                case 8 when opc1 == 0: // RXMD
                    value = x.Mantissa;
                    peek = true;
                    break;
                case 9 when opc1 == 0: // RYMD
                    value = y.Mantissa;
                    last = true;
                    break;
                case 10 when opc1 == 0: // REFD
                    low = ((uint)x.Exponent & ExponentMask) | (uint)shift << 14 | comparison << 20 | (engaged ? EngagedBit : 0) | x.Flags << 28;
                    high = ((uint)y.Exponent & ExponentMask) | y.Flags << 28;
                    return true;
                default:
                    low = 0;
                    high = 0;
                    return false;
            }
            low = (uint)value;
            high = (uint)(value >> 32);
            if (!peek)
            {
                engaged = !last;
            }
            return true;
        }

        private void Compare()
        {
            var exponents = SignExtend((uint)(x.Exponent - y.Exponent));
            var mantissas = (long)(x.Mantissa - y.Mantissa);
            shift = Math.Min(Math.Abs(exponents), 63);
            if (exponents < 0 || (exponents == 0 && mantissas < 0))
            {
                comparison = Less;
            }
            else
            {
                comparison = exponents == 0 && mantissas == 0 ? Equal : Greater;
            }
        }

        // The signs of the operands stay, the sign of the result is decided when it is read
        private void Add(bool subtract)
        {
            if (x.NaN)
            {
                return;
            }
            var first = XIsLarger ? x : y;
            var second = XIsLarger ? y : x;
            var addend = Stick(second.Mantissa >> shift, (second.Mantissa & ((1ul << shift) - 1)) != 0);
            if (x.Negative != y.Negative != subtract)
            {
                addend = 0 - addend;
            }
            x.Mantissa = (first.Mantissa & ~UnusedBits) + addend;
            x.Exponent = first.Exponent;
        }

        private void HalveExponent()
        {
            if (x.NaN)
            {
                return;
            }
            x.Mantissa &= ~UnusedBits;
            if ((x.Exponent & 1) == 0)
            {
                x.Mantissa <<= 1;
            }
            x.Exponent = SignExtend((uint)((x.Exponent + 3) >> 1));
        }

        private void Normalise()
        {
            if (x.NaN)
            {
                return;
            }
            var zeros = BitOperations.LeadingZeroCount(x.Mantissa);
            if (x.Mantissa == 0)
            {
                // Far below the smallest double
                zeros = 63;
                x.Exponent = 2 * ZeroExponent;
            }
            x.Mantissa = Stick(x.Mantissa << zeros, false);
            ChangeExponent(1 - zeros);
        }

        // To the nearest, to the even one from the middle
        private void Round(int lowestBit)
        {
            var half = 1ul << (lowestBit - 1);
            Increase(((x.Mantissa >> lowestBit) & 1) != 0 ? half : half - StickyBit);
        }

        private void Increase(ulong value)
        {
            if (x.NaN)
            {
                return;
            }
            x.Mantissa += value;
            if (x.Mantissa < value)
            {
                ChangeExponent(1);
            }
        }

        private void ChangeExponent(int change)
        {
            if (!x.NaN)
            {
                x.Exponent = SignExtend((uint)(x.Exponent + change));
            }
        }

        private void WriteResult(ulong mantissa, int exponent)
        {
            if (!x.NaN)
            {
                x.Mantissa = mantissa;
                x.Exponent = SignExtend((uint)exponent);
            }
        }

        // Z, C and V, N is the engaged flag
        private uint ComparisonFlags()
        {
            if (x.NaN || y.NaN)
            {
                return 1;
            }
            if ((x.Zero && y.Zero) || (comparison == Equal && x.Negative == y.Negative))
            {
                return 6;
            }
            var greater = x.Negative != y.Negative ? y.Negative : XIsLarger != x.Negative;
            return greater ? 2u : 0;
        }

        private ulong Pack(Result result, int fractionBits, int exponentBits)
        {
            var infinity = ((1ul << exponentBits) - 1) << fractionBits;
            var quiet = 1ul << (fractionBits - 1);
            var signBit = 1ul << (fractionBits + exponentBits);
            var fraction = (1ul << fractionBits) - 1;
            var single = result == Result.Root || result == Result.General;
            if (x.NaN || (y.NaN && !single))
            {
                var nan = x.NaN ? x : y;
                return (nan.Negative ? signBit : 0) | infinity | quiet | (nan.Mantissa >> (62 - fractionBits) & fraction);
            }

            bool negative;
            bool invalid;
            switch (result)
            {
                case Result.Sum:
                case Result.Difference:
                    var second = y.Negative != (result == Result.Difference);
                    // The difference of equal numbers is +0
                    negative = comparison == Equal ? x.Negative && second : XIsLarger ? x.Negative : second;
                    invalid = x.Infinite && y.Infinite && x.Negative != second;
                    break;
                case Result.Product:
                    negative = x.Negative != y.Negative;
                    invalid = (x.Zero && y.Infinite) || (x.Infinite && y.Zero);
                    break;
                case Result.Quotient:
                    negative = x.Negative != y.Negative;
                    invalid = (x.Zero && y.Zero) || (x.Infinite && y.Infinite);
                    break;
                case Result.Root:
                    negative = x.Negative;
                    invalid = x.Negative && !x.Zero;
                    break;
                default:
                    negative = x.Negative;
                    invalid = false;
                    break;
            }
            if (invalid)
            {
                return signBit | infinity | quiet;
            }

            var sign = negative ? signBit : 0;
            var exponent = x.Exponent + (1 << (exponentBits - 1));
            if (exponent <= 0)
            {
                // Denormals are not supported, neither as operands nor as results
                return sign;
            }
            if (exponent >= (1 << exponentBits) - 1)
            {
                return sign | infinity;
            }
            return sign | (ulong)exponent << fractionBits | (x.Mantissa >> (63 - fractionBits) & fraction);
        }

        // The number is the sum with IntegerOffset and rounded
        private long ToInteger(long minimum, long maximum)
        {
            if (x.NaN)
            {
                return maximum;
            }
            if (x.Exponent == 0)
            {
                var value = (long)(x.Mantissa >> DoubleLowestBit) - (1L << 52) - (1L << 32);
                if (value >= minimum && value <= maximum)
                {
                    return value;
                }
            }
            return x.Negative ? minimum : maximum;
        }

        // Eight bits for the middle of the interval given by the seven bits below the leading one
        private static uint Reciprocal(ulong mantissa)
        {
            var index = (uint)(mantissa >> 55) & 0x7f;
            var divisor = 2 * index + 257;
            return ((1u << 17) + divisor) / (2 * divisor) << 23;
        }

        // Nine bits for the middle of the interval given by the eight highest bits
        private static uint ReciprocalSquareRoot(ulong mantissa)
        {
            var index = (uint)(mantissa >> 56);
            return index < 64 ? 0 : (uint)Math.Round(512 / Math.Sqrt((2 * index + 1) / 128.0)) << 22;
        }

        private static ulong Stick(ulong mantissa, bool lost)
        {
            return (mantissa & ~UnusedBits) | (lost || (mantissa & UnusedBits) != 0 ? StickyBit : 0);
        }

        private static int SignExtend(uint exponent)
        {
            return (int)(exponent << 18) >> 18;
        }

        private bool XIsLarger => (comparison & Greater) != 0;

        private Number x;
        private Number y;
        private int shift;
        private uint comparison;
        private bool engaged;

        // 2^52 + 2^32, the lowest bit of a double with this exponent is 1
        private static readonly Number IntegerOffset = new Number { Mantissa = 1ul << 62 | 1ul << 42, Exponent = IntegerExponent };

        private const int SingleLowestBit = 40;
        private const int DoubleLowestBit = 11;
        private const int IntegerExponent = 0x33;
        private const int ZeroExponent = -0x800;
        private const ulong StickyBit = 0x80;
        private const ulong UnusedBits = 0x7f;
        private const ulong HighWord = 0xffffffff00000000;
        private const uint ExponentMask = 0x3fff;
        private const uint EngagedBit = 1 << 22;
        private const uint Version = 4;
        private const uint Less = 0;
        private const uint Greater = 1;
        private const uint Equal = 3;

        // In the order of the instructions that read them
        private enum Result
        {
            Sum,
            Difference,
            Product,
            Quotient,
            Root,
            General,
        }

        private struct Number
        {
            public static Number FromDouble(ulong value)
            {
                return Unpack(value, 52, 11);
            }

            public static Number FromSingle(uint value)
            {
                return Unpack(value, 23, 8);
            }

            public bool Negative => (Flags & 8) != 0;
            public bool Zero => (Flags & 4) != 0;
            public bool Infinite => (Flags & 2) != 0;
            public bool NaN => (Flags & 1) != 0;

            public ulong Mantissa;
            public int Exponent;
            public uint Flags;

            private static Number Unpack(ulong value, int fractionBits, int exponentBits)
            {
                var fraction = value & ((1ul << fractionBits) - 1);
                var exponent = (int)(value >> fractionBits) & ((1 << exponentBits) - 1);
                var sign = (uint)(value >> (fractionBits + exponentBits)) << 3;
                if (exponent == 0)
                {
                    return new Number { Exponent = ZeroExponent, Flags = sign | 4 };
                }
                var special = exponent == (1 << exponentBits) - 1;
                if (special && fraction == 0)
                {
                    return new Number { Mantissa = 1ul << 62, Exponent = -ZeroExponent, Flags = sign | 2 };
                }
                return new Number
                {
                    Mantissa = 1ul << 62 | fraction << (62 - fractionBits),
                    Exponent = exponent - (1 << (exponentBits - 1)),
                    Flags = sign | (special ? 1u : 0),
                };
            }
        }
    }
}
