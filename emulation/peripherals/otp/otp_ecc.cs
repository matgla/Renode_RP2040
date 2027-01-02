/**
 * otp_ecc.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Code of an OTP row of RP2350 (datasheet 13.6): data in bits 15:0, modified Hamming code in 21:16. Bits 23:22 are
    // both set when the whole row is stored inverted (bit repair by polarity).
    //
    // Measured with tests/hardware/otp_questions: the lower 5 bits of the syndrome select the data bit that is inverted,
    // also when two bits are wrong. The data is then wrong, only the guarded reads report it.
    public static class OtpEcc
    {
        public static uint Encode(ushort data)
        {
            uint row = data;
            for (var i = 0; i < ParityMasks.Length; ++i)
            {
                row |= Parity(row & ParityMasks[i]) << (DataBits + i);
            }
            return row;
        }

        // False when the row has an error that can not be corrected, data is what the unguarded read returns then
        public static bool TryDecode(uint row, out ushort data)
        {
            if ((row & PolarityMask) == PolarityMask)
            {
                row = ~row;
            }
            row &= CodeMask;
            data = (ushort)row;
            var syndrome = (Encode(data) ^ row) >> DataBits;
            if (syndrome == 0)
            {
                return true;
            }
            var position = syndrome & 0x1f;
            var isDataBit = false;
            for (var bit = 0; bit < DataBits; ++bit)
            {
                if ((Encode((ushort)(1 << bit)) >> DataBits & 0x1f) == position)
                {
                    data ^= (ushort)(1 << bit);
                    isDataBit = true;
                    break;
                }
            }
            var isCodeBit = (position & (position - 1)) == 0;
            // The whole code word has an even number of ones
            return Parity(row) == 1 && (isDataBit || isCodeBit);
        }

        private static uint Parity(uint value)
        {
            value ^= value >> 16;
            value ^= value >> 8;
            value ^= value >> 4;
            value ^= value >> 2;
            value ^= value >> 1;
            return value & 1;
        }

        private const int DataBits = 16;
        private const uint CodeMask = 0x3fffff;
        private const uint PolarityMask = 0xc00000;

        // The last one covers the other five bits of the code, too
        private static readonly uint[] ParityMasks = { 0x00ad5b, 0x00366d, 0x00c78e, 0x0007f0, 0x00f800, 0x1fffff };
    }
}
