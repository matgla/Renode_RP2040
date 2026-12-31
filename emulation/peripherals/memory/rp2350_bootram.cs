/**
 * rp2350_bootram.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // The 1 kB bootram (BOOTRAM_BASE): plain memory with XOR, SET and CLEAR
    // aliases at +0x1000, +0x2000 and +0x3000. The bootrom writes its
    // diagnostics through the XOR alias (BT8) and uses 8 and 16-bit writes.
    public class RP2350BootRam : BasicDoubleWordPeripheral, IBytePeripheral, IWordPeripheral, IKnownSize
    {
        public RP2350BootRam(IMachine machine, ulong address) : base(machine)
        {
            data = new byte[Size];
            var sysbus = machine.GetSystemBus(this);
            sysbus.Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            sysbus.Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            sysbus.Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
        }

        public long Size { get { return 0x400; } }

        public const ulong aliasSize = 0x400;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        public override uint ReadDoubleWord(long offset)
        {
            return data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            data[offset] = (byte)(value & 0xff);
            data[offset + 1] = (byte)((value >> 8) & 0xff);
            data[offset + 2] = (byte)((value >> 16) & 0xff);
            data[offset + 3] = (byte)((value >> 24) & 0xff);
        }

        public byte ReadByte(long offset)
        {
            return data[offset];
        }

        public void WriteByte(long offset, byte value)
        {
            data[offset] = value;
        }

        public ushort ReadWord(long offset)
        {
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        public void WriteWord(long offset, ushort value)
        {
            data[offset] = (byte)(value & 0xff);
            data[offset + 1] = (byte)((value >> 8) & 0xff);
        }

        [ConnectionRegion("XOR")]
        public uint ReadDoubleWordXor(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("XOR")]
        public void WriteDoubleWordXor(long offset, uint value)
        {
            WriteDoubleWord(offset, ReadDoubleWord(offset) ^ value);
        }

        [ConnectionRegion("SET")]
        public uint ReadDoubleWordSet(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("SET")]
        public void WriteDoubleWordSet(long offset, uint value)
        {
            WriteDoubleWord(offset, ReadDoubleWord(offset) | value);
        }

        [ConnectionRegion("CLEAR")]
        public uint ReadDoubleWordClear(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("CLEAR")]
        public void WriteDoubleWordClear(long offset, uint value)
        {
            WriteDoubleWord(offset, ReadDoubleWord(offset) & ~value);
        }

        [ConnectionRegion("XOR")]
        public byte ReadByteXor(long offset)
        {
            return ReadByte(offset);
        }

        [ConnectionRegion("XOR")]
        public void WriteByteXor(long offset, byte value)
        {
            WriteByte(offset, (byte)(ReadByte(offset) ^ value));
        }

        [ConnectionRegion("SET")]
        public byte ReadByteSet(long offset)
        {
            return ReadByte(offset);
        }

        [ConnectionRegion("SET")]
        public void WriteByteSet(long offset, byte value)
        {
            WriteByte(offset, (byte)(ReadByte(offset) | value));
        }

        [ConnectionRegion("CLEAR")]
        public byte ReadByteClear(long offset)
        {
            return ReadByte(offset);
        }

        [ConnectionRegion("CLEAR")]
        public void WriteByteClear(long offset, byte value)
        {
            WriteByte(offset, (byte)(ReadByte(offset) & ~value));
        }

        [ConnectionRegion("XOR")]
        public ushort ReadWordXor(long offset)
        {
            return ReadWord(offset);
        }

        [ConnectionRegion("XOR")]
        public void WriteWordXor(long offset, ushort value)
        {
            WriteWord(offset, (ushort)(ReadWord(offset) ^ value));
        }

        [ConnectionRegion("SET")]
        public ushort ReadWordSet(long offset)
        {
            return ReadWord(offset);
        }

        [ConnectionRegion("SET")]
        public void WriteWordSet(long offset, ushort value)
        {
            WriteWord(offset, (ushort)(ReadWord(offset) | value));
        }

        [ConnectionRegion("CLEAR")]
        public ushort ReadWordClear(long offset)
        {
            return ReadWord(offset);
        }

        [ConnectionRegion("CLEAR")]
        public void WriteWordClear(long offset, ushort value)
        {
            WriteWord(offset, (ushort)(ReadWord(offset) & ~value));
        }

        public override void Reset()
        {
            // The contents stay, as in SRAM: the bootrom clears what it wants to have cleared
        }

        private readonly byte[] data;
    }
}
