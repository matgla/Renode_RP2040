/**
 * OtpEccTests.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Peripherals.Miscellaneous;
using Xunit;

namespace Antmicro.Renode.Peripherals.Tests.OTP
{
    public class OtpEccTests
    {
        // 48 is the row NUM_GPIOS of RP2350B. The others are calculated with the C code of the datasheet, 13.6.2
        [Theory]
        [InlineData(0x0000, 0x000000)]
        [InlineData(0x0030, 0x030030)]
        [InlineData(0x0001, 0x230001)]
        [InlineData(0xffff, 0x1effff)]
        [InlineData(0x1234, 0x191234)]
        public void Encode_GivesTheRowOfTheChip(int data, int row)
        {
            Assert.Equal((uint)row, OtpEcc.Encode((ushort)data));
        }

        [Fact]
        public void EveryValue_IsDecoded_AlsoInverted()
        {
            for (var data = 0; data <= ushort.MaxValue; ++data)
            {
                var row = OtpEcc.Encode((ushort)data);
                Assert.True(OtpEcc.TryDecode(row, out var decoded));
                Assert.Equal(data, decoded);
                Assert.True(OtpEcc.TryDecode(~row & 0xffffff, out decoded));
                Assert.Equal(data, decoded);
            }
        }

        [Fact]
        public void EverySingleError_IsCorrected()
        {
            for (var data = 0; data <= ushort.MaxValue; ++data)
            {
                var row = OtpEcc.Encode((ushort)data);
                for (var bit = 0; bit < 22; ++bit)
                {
                    Assert.True(OtpEcc.TryDecode(row ^ 1u << bit, out var decoded));
                    Assert.Equal(data, decoded);
                }
            }
        }

        [Fact]
        public void EveryDoubleError_IsDetected()
        {
            for (var data = 0; data <= ushort.MaxValue; data += 13)
            {
                var row = OtpEcc.Encode((ushort)data);
                for (var first = 0; first < 22; ++first)
                {
                    for (var second = first + 1; second < 22; ++second)
                    {
                        Assert.False(OtpEcc.TryDecode(row ^ 1u << first ^ 1u << second, out _));
                    }
                }
            }
        }

        // Lock rows of a new chip read through OTP_DATA, measured with tests/hardware/otp_questions. A guarded read of the
        // rows with two errors is a bus fault
        [Theory]
        [InlineData(0x040404, 0x0504, true)]
        [InlineData(0x151515, 0x1505, true)]
        [InlineData(0x3f3f3f, 0x3f37, false)]
        [InlineData(0x141414, 0x1410, false)]
        public void RowWithErrors_IsReadAsOnTheChip(int row, int data, bool corrected)
        {
            Assert.Equal(corrected, OtpEcc.TryDecode((uint)row, out var decoded));
            Assert.Equal(data, decoded);
        }
    }
}
