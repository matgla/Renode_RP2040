/**
 * sio_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class FifoStatus
    {
        public bool Roe { get; set; }
        public bool Wof { get; set; }
    }

    public class Divider
    {
        public uint Dividend { get; set; }
        public uint Divisor { get; set; }
        public uint Quotient { get; set; }
        public uint Remainder { get; set; }

        public bool Ready { get; set; }
        public bool Dirty { get; set; }

        public void Calculate(bool signed)
        {
            // Divide by zero: the datasheets do not define a result, so keep the previous one (Q1).
            if (Divisor != 0)
            {
                if (signed)
                {
                    // 64-bit division avoids an overflow exception for 0x80000000 / -1.
                    Quotient = (uint)((long)(int)Dividend / (int)Divisor);
                    Remainder = (uint)((long)(int)Dividend % (int)Divisor);
                }
                else
                {
                    Quotient = Dividend / Divisor;
                    Remainder = Dividend % Divisor;
                }
            }
            Ready = true;
            Dirty = true;
        }

        public void Reset()
        {
            Dividend = 0;
            Divisor = 0;
            Quotient = 0;
            Remainder = 0;
            Ready = true;
            Dirty = false;
        }
    }
}
