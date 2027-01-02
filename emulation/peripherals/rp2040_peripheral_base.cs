/**
 * basic_rp2040_peripheral.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */


using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;
using IronPython.Modules;
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals
{

    public interface IRP2040Peripheral : IKnownSize, IDoubleWordPeripheral
    {
        void WriteDoubleWordXor(long offset, uint value);
        void WriteDoubleWordSet(long offset, uint value);
        void WriteDoubleWordClear(long offset, uint value);
    }

    // A model that RESETS can not reset with Reset(), because that one resets the whole machine: state that belongs to
    // other blocks, or comes from outside of the chip, has to stay
    public interface IBlockResettable
    {
        void ResetBlock();
    }

    // A model that has to know that RESETS holds it in reset, because it is not used only through its registers
    public interface IInformedOfReset
    {
        bool InReset { get; set; }
    }

    // A model whose registers can be reached while RESETS holds it in reset. It decides itself which writes are lost
    public interface IAccessibleInReset : IInformedOfReset
    {
    }

    public abstract class RP2040PeripheralBase : BasicDoubleWordPeripheral, IBytePeripheral, IWordPeripheral, IRP2040Peripheral
    {
        public RP2040PeripheralBase(IMachine machine, ulong address) : base(machine)
        {
            // sysbus.Register(this, new BusRangeRegistration(new Antmicro.Renode.Core.Range(address, (ulong)Size)));
            sysbus.Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            sysbus.Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            sysbus.Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value)
        {
            WriteAlias(offset, RegistersCollection.Read(offset) ^ value, value);
        }

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value)
        {
            WriteAlias(offset, RegistersCollection.Read(offset) | value, 0);
        }

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value)
        {
            WriteAlias(offset, RegistersCollection.Read(offset) & (~value), value);
        }

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset)
        {
            return RegistersCollection.Read(offset);
        }

        [ConnectionRegion("SET")]
        public virtual uint WriteDoubleWordSet(long offset)
        {
            return RegistersCollection.Read(offset);
        }

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset)
        {
            return RegistersCollection.Read(offset);
        }

        // Bits of a register that are cleared by writing 1
        protected virtual uint WriteOneToClearMask(long offset)
        {
            return 0;
        }

        // An alias is a read and a write. A write-one-to-clear bit that is set
        // would be written back and cleared by a write to another bit, and the
        // CLEAR alias would never clear it. Measured on RP2350 (BADWRITE of XOSC
        // and ROSC, LOCK_N of PLL): the XOR and CLEAR aliases clear such a bit
        // when the write names it, the SET alias never does.
        private void WriteAlias(long offset, uint result, uint cleared)
        {
            var mask = WriteOneToClearMask(offset);
            RegistersCollection.Write(offset, (result & ~mask) | (cleared & mask));
        }

        public virtual byte ReadByte(long offset)
        {
            long alignedAddress = offset - (offset % 4);
            int shift = (int)(offset % 4) * 8;
            return (byte)(RegistersCollection.Read(alignedAddress) >> shift);
        }

        public virtual void WriteByte(long offset, byte value)
        {
            long alignedAddress = offset - (offset % 4);
            int shift = (int)(offset % 4) * 8;
            uint original = RegistersCollection.Read(alignedAddress) & ~(0xFFu << shift);
            RegistersCollection.Write(alignedAddress, original | ((uint)value << shift));
        }


        public virtual ushort ReadWord(long offset)
        {
            long alignedAddress = offset - (offset % 4);
            int shift = (int)(offset % 4) * 8;
            return (ushort)(RegistersCollection.Read(alignedAddress) >> shift);
        }

        public virtual void WriteWord(long offset, ushort value)
        {
            long alignedAddress = offset - (offset % 4);
            int shift = (int)(offset % 4) * 8;
            uint original = RegistersCollection.Read(alignedAddress) & ~(0xFFFFu << shift);
            RegistersCollection.Write(alignedAddress, original | ((uint)value << shift));
        }

        public long Size
        {
            get { return 0x1000; }
        }

        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;
    }

}

