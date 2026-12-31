/**
 * rp2350_qmi.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals.SPI
{
    // QMI direct serial mode (RP2350 datasheet 12.14.5), as the XIP SSI of
    // RP2040: the flash chip is a registered peripheral, memory-mapped reads
    // do not go through here (flash0 is mapped memory).
    //
    // Immediate model: a DIRECT_TX write transmits at once and puts the answer
    // into the RX FIFO, the clock divider is stored. BUSY is seen only when a
    // full RX FIFO stalls the interface, records wait in the TX FIFO then.
    // AUTO_CS0N is not modelled: without time there is no end of BUSY that
    // would deassert the chip select.
    public class RP2350QMI : NullRegistrationPointPeripheralContainer<ISPIPeripheral>, IDoubleWordPeripheral, IKnownSize
    {
        public long Size { get { return 0x1000; } }

        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        // The datasheet gives no depth. The levels have 3 bits, so it can't be 8.
        private const int FifoDepth = 4;

        public RP2350QMI(IMachine machine, ulong address, IGPIOReceiver chipSelect) : base(machine)
        {
            registers = new DoubleWordRegisterCollection(this);
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
            this.chipSelect = chipSelect;
            DefineRegisters();
            Reset();
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value)
        {
            registers.Write(offset, registers.Read(offset) ^ value);
        }

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value)
        {
            registers.Write(offset, registers.Read(offset) | value);
        }

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value)
        {
            registers.Write(offset, registers.Read(offset) & (~value));
        }

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset)
        {
            return registers.Read(offset);
        }

        [ConnectionRegion("SET")]
        public virtual uint ReadDoubleWordSet(long offset)
        {
            return registers.Read(offset);
        }

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset)
        {
            return registers.Read(offset);
        }

        public uint ReadDoubleWord(long offset)
        {
            return registers.Read(offset);
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            registers.Write(offset, value);
        }

        public override void Reset()
        {
            registers.Reset();
            txFifo.Clear();
            rxFifo.Clear();
            cs0Asserted = false;
        }

        private void DefineRegisters()
        {
            Registers.DIRECT_CSR.Define(registers, resetValue: 0x01800000)
                .WithFlag(0, out enabled, name: "EN")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => enabled.Value && txFifo.Count != 0, name: "BUSY")
                .WithFlag(2, writeCallback: (_, value) => OnAssertCs0(value), name: "ASSERT_CS0N")
                .WithFlag(3, name: "ASSERT_CS1N")
                .WithReservedBits(4, 2)
                .WithFlag(6, writeCallback: (_, value) =>
                {
                    if (value)
                    {
                        this.Log(LogLevel.Warning, "AUTO_CS0N is not modelled, use ASSERT_CS0N");
                    }
                }, name: "AUTO_CS0N")
                .WithFlag(7, name: "AUTO_CS1N")
                .WithReservedBits(8, 2)
                .WithFlag(10, FieldMode.Read, valueProviderCallback: _ => txFifo.Count >= FifoDepth, name: "TXFULL")
                .WithFlag(11, FieldMode.Read, valueProviderCallback: _ => txFifo.Count == 0, name: "TXEMPTY")
                .WithValueField(12, 3, FieldMode.Read, valueProviderCallback: _ => (uint)txFifo.Count, name: "TXLEVEL")
                .WithReservedBits(15, 1)
                .WithFlag(16, FieldMode.Read, valueProviderCallback: _ => rxFifo.Count == 0, name: "RXEMPTY")
                .WithFlag(17, FieldMode.Read, valueProviderCallback: _ => rxFifo.Count >= FifoDepth, name: "RXFULL")
                .WithValueField(18, 3, FieldMode.Read, valueProviderCallback: _ => (uint)rxFifo.Count, name: "RXLEVEL")
                .WithReservedBits(21, 1)
                .WithValueField(22, 8, name: "CLKDIV")
                .WithValueField(30, 2, name: "RXDELAY")
                // After the chip selects of the same write
                .WithWriteCallback((_, __) => TransmitPending());

            Registers.DIRECT_TX.Define(registers)
                .WithValueField(0, 32, valueProviderCallback: _ => 0u,
                    writeCallback: (_, value) => DirectTxWrite((uint)value), name: "DIRECT_TX");

            Registers.DIRECT_RX.Define(registers)
                .WithValueField(0, 16, FieldMode.Read, valueProviderCallback: _ => PopRx(), name: "DIRECT_RX")
                .WithReservedBits(16, 16);

            // Memory windows: stored only, memory-mapped accesses do not
            // go through the QMI in this model.
            DefineStoredRegister(Registers.M0_TIMING, 0x40000004, 0xf3fff7ff, "M0_TIMING");
            DefineStoredRegister(Registers.M0_RFMT, 0x00001000, 0x1007d3ff, "M0_RFMT");
            DefineStoredRegister(Registers.M0_RCMD, 0x0000a003, 0x0000ffff, "M0_RCMD");
            DefineStoredRegister(Registers.M0_WFMT, 0x00001000, 0x1007d3ff, "M0_WFMT");
            DefineStoredRegister(Registers.M0_WCMD, 0x0000a002, 0x0000ffff, "M0_WCMD");
            DefineStoredRegister(Registers.M1_TIMING, 0x40000004, 0xf3fff7ff, "M1_TIMING");
            DefineStoredRegister(Registers.M1_RFMT, 0x00001000, 0x1007d3ff, "M1_RFMT");
            DefineStoredRegister(Registers.M1_RCMD, 0x0000a003, 0x0000ffff, "M1_RCMD");
            DefineStoredRegister(Registers.M1_WFMT, 0x00001000, 0x1007d3ff, "M1_WFMT");
            DefineStoredRegister(Registers.M1_WCMD, 0x0000a002, 0x0000ffff, "M1_WCMD");

            // Address translation: stored only, identity mapping at reset
            for (var i = 0; i < 8; ++i)
            {
                var offset = (long)Registers.ATrans0 + 4 * i;
                DefineStoredRegister(offset, (uint)(0x04000000 + (i % 4) * 0x400), 0x07ff0fff, "ATRANS" + i);
            }
        }

        private void DefineStoredRegister(long offset, uint resetValue, uint mask, string name)
        {
            IValueRegisterField field;
            registers.DefineRegister(offset, resetValue: resetValue)
                .WithValueField(0, 32, out field, name: name)
                .WithWriteCallback((_, __) => field.Value &= mask);
        }

        private void DefineStoredRegister(Registers register, uint resetValue, uint mask, string name)
        {
            DefineStoredRegister((long)register, resetValue, mask, name);
        }

        // ASSERT_CS0N 1 -> 0 deasserts the chip select (pin goes to 1), which
        // ends the command; asserting it starts a new one.
        private void OnAssertCs0(bool value)
        {
            if (value == cs0Asserted)
            {
                return;
            }
            cs0Asserted = value;
            chipSelect.OnGPIO(0, !value);
        }

        private uint PopRx()
        {
            if (rxFifo.Count == 0)
            {
                return 0;
            }
            var value = rxFifo.Dequeue();
            TransmitPending();
            return value;
        }

        private void DirectTxWrite(uint value)
        {
            if (txFifo.Count >= FifoDepth)
            {
                this.Log(LogLevel.Warning, "DIRECT_TX written when full, 0x{0:X} is ignored", value);
                return;
            }
            txFifo.Enqueue(value);
            TransmitPending();
        }

        private void TransmitPending()
        {
            // Records written with EN = 0 wait for it, the bootrom loads its commands so.
            // A full RX FIFO stalls the interface, no answer is dropped
            while (enabled.Value && txFifo.Count != 0 && rxFifo.Count < FifoDepth)
            {
                TransmitRecord(txFifo.Dequeue());
            }
        }

        private void TransmitRecord(uint record)
        {
            var data = (ushort)(record & 0xffff);
            var dwidth = ((record >> 18) & 1) != 0;
            var noPush = ((record >> 20) & 1) != 0;

            uint response;
            if (!cs0Asserted)
            {
                // No chip is selected, or the missing one on CS1N: the lines are pulled up
                response = dwidth ? 0xffffu : 0xffu;
            }
            else if (dwidth)
            {
                var low = RegisteredPeripheral.Transmit((byte)(data & 0xff));
                var high = RegisteredPeripheral.Transmit((byte)((data >> 8) & 0xff));
                response = low | ((uint)high << 8);
            }
            else
            {
                response = RegisteredPeripheral.Transmit((byte)(data & 0xff));
            }

            if (!noPush)
            {
                rxFifo.Enqueue(response);
            }
        }

        private DoubleWordRegisterCollection registers;
        private IGPIOReceiver chipSelect;
        private IFlagRegisterField enabled;
        private readonly Queue<uint> txFifo = new Queue<uint>();
        private readonly Queue<uint> rxFifo = new Queue<uint>();
        private bool cs0Asserted;

        private enum Registers
        {
            DIRECT_CSR = 0x00,
            DIRECT_TX = 0x04,
            DIRECT_RX = 0x08,
            M0_TIMING = 0x0c,
            M0_RFMT = 0x10,
            M0_RCMD = 0x14,
            M0_WFMT = 0x18,
            M0_WCMD = 0x1c,
            M1_TIMING = 0x20,
            M1_RFMT = 0x24,
            M1_RCMD = 0x28,
            M1_WFMT = 0x2c,
            M1_WCMD = 0x30,
            ATrans0 = 0x34
        }
    }
}
