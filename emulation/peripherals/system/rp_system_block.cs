/**
 * rp_system_block.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Bus behaviour shared by the small system blocks. A narrow write is replicated over all 32 bits. While RESETS holds the
    // block in reset its registers read their reset values and writes are lost. Measured on RP2350 with
    // tests/hardware/sysblocks_questions (Q7, Q8), RP2040 is assumed to be the same.
    public abstract class RpSystemBlock : RP2040PeripheralBase, IAccessibleInReset
    {
        protected RpSystemBlock(IMachine machine, ulong address) : base(machine, address)
        {
        }

        public bool InReset { get; set; }

        public override void WriteDoubleWord(long offset, uint value)
        {
            if (CanWrite(offset))
            {
                base.WriteDoubleWord(offset, value);
            }
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            if (CanWrite(offset))
            {
                base.WriteDoubleWordXor(offset, value);
            }
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (CanWrite(offset))
            {
                base.WriteDoubleWordSet(offset, value);
            }
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (CanWrite(offset))
            {
                base.WriteDoubleWordClear(offset, value);
            }
        }

        public override void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public override void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        private bool CanWrite(long offset)
        {
            if (InReset)
            {
                this.Log(LogLevel.Warning, "Write to 0x{0:X} is lost, the block is in reset", offset);
            }
            return !InReset;
        }
    }
}
