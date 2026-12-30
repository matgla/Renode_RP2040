/**
 * rp_sio_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // SIO parts shared by RP2040 and RP2350: CPUID, GPIO, inter-core FIFOs and spinlocks.
    // Chip specific parts (GPIO register blocks, HI GPIO bank, doorbells) live in the derived classes.
    // Hardware has no XOR/SET/CLEAR aliases, so this is a plain double-word peripheral:
    // 8 and 16-bit accesses are replicated on all byte lanes of the aligned word (D3).
    public abstract class RpSioBase : BasicDoubleWordPeripheral, IBytePeripheral, IWordPeripheral, IKnownSize
    {
        protected RpSioBase(Machine machine, ulong address, RpGpioBase gpio, int fifoDepth) : base(machine)
        {
            _ = address; // kept for the REPL, registration uses Size
            this.gpio = gpio;
            this.fifoDepth = fifoDepth;
            fifo = new[] { new Queue<uint>(), new Queue<uint>() };
            fifoStatus = new[] { new FifoStatus(), new FifoStatus() };
            spinlocks = new bool[NumberOfSpinlocks];
            fifoIrq = new[] { new GPIO(), new GPIO() };
            for (var i = 0; i < validBitsByRegister.Length; ++i)
            {
                validBitsByRegister[i] = 0xffffffff;
            }
        }

        public override void Reset()
        {
            base.Reset();
            lock (sync)
            {
                for (var i = 0; i < NumberOfCores; ++i)
                {
                    fifo[i].Clear();
                    fifoStatus[i].Roe = false;
                    fifoStatus[i].Wof = false;
                }
                for (var i = 0; i < spinlocks.Length; ++i)
                {
                    spinlocks[i] = false;
                }
                for (var i = 0; i < NumberOfCores; ++i)
                {
                    UpdateInterrupts(i);
                }
            }
        }

        public long Size => 0x1000;

        public byte ReadByte(long offset)
        {
            return (byte)(ReadDoubleWord(offset & ~3L) >> (int)((offset & 3) * 8));
        }

        public void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public ushort ReadWord(long offset)
        {
            return (ushort)(ReadDoubleWord(offset & ~3L) >> (int)((offset & 2) * 8));
        }

        public void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        protected int CurrentCore()
        {
            return machine.SystemBus.GetCPUSlot(machine.SystemBus.GetCurrentCPU());
        }

        protected void DefineCommonRegisters()
        {
            Registers.CPUID.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => (ulong)CurrentCore(), name: "CPUID");

            Registers.GPIO_IN.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ReadGpio(GpioRegister.InLo), name: "GPIO_IN");
            Registers.GPIO_HI_IN.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ReadGpio(GpioRegister.InHi), name: "GPIO_HI_IN");

            DefineFifoRegisters();
            DefineSpinlockRegisters();
        }

        // One OUT/OE block: Put, Set, Clear and Xor, stride bytes apart.
        // validBits masks writes to the block, applied in WriteGpio.
        protected void DefineGpioRegisterBlock(long first, int stride, GpioRegister register, string name, uint validBits)
        {
            validBitsByRegister[(int)register] = validBits;
            var operations = new[] { GpioOperation.Put, GpioOperation.Set, GpioOperation.Clear, GpioOperation.Xor };
            var isHi = register == GpioRegister.OutHi || register == GpioRegister.OeHi;
            for (var i = 0; i < operations.Length; ++i)
            {
                var operation = operations[i];
                var target = register;
                var suffix = operation == GpioOperation.Put ? "" : "_" + operation.ToString().ToUpper();
                var field = RegistersCollection.DefineRegister(first + i * stride);
                var registerName = "GPIO_" + (isHi ? "HI_" : "") + name + suffix;
                if (operation == GpioOperation.Put)
                {
                    field.WithValueField(0, 32, valueProviderCallback: _ => ReadGpio(target),
                        writeCallback: (_, value) => WriteGpio(target, operation, (uint)value), name: registerName);
                }
                else
                {
                    field.WithValueField(0, 32, FieldMode.Write,
                        writeCallback: (_, value) => WriteGpio(target, operation, (uint)value), name: registerName);
                }
            }
        }

        // GPIO access shared by SIO registers and GPIO coprocessor
        public uint ReadGpio(GpioRegister register)
        {
            switch (register)
            {
                case GpioRegister.OutLo:
                case GpioRegister.InLo:
                    return gpio.GetGpioStateBitmap();
                case GpioRegister.OeLo:
                    return gpio.GetOutputEnableBitmap();
                case GpioRegister.OutHi:
                    return ReadGpioHiOut();
                case GpioRegister.InHi:
                    return ReadGpioHiIn();
                case GpioRegister.OeHi:
                    return ReadGpioHiOe();
                default:
                    return 0;
            }
        }

        public void WriteGpio(GpioRegister register, GpioOperation operation, uint value)
        {
            value &= validBitsByRegister[(int)register];
            switch (register)
            {
                case GpioRegister.OutLo:
                    switch (operation)
                    {
                        case GpioOperation.Put: gpio.SetGpioBitmap(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Xor: gpio.XorGpioBitset(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Set: gpio.SetGpioBitset(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Clear: gpio.ClearGpioBitset(value, RpGpioFunction.SIO); break;
                    }
                    break;
                case GpioRegister.OeLo:
                    switch (operation)
                    {
                        case GpioOperation.Put: gpio.SetOutputEnableBitmap(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Xor: gpio.XorOutputEnableBitset(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Set: gpio.SetOutputEnableBitset(value, RpGpioFunction.SIO); break;
                        case GpioOperation.Clear: gpio.ClearOutputEnableBitset(value, RpGpioFunction.SIO); break;
                    }
                    break;
                case GpioRegister.OutHi:
                    WriteGpioHiOut(operation, value);
                    break;
                case GpioRegister.OeHi:
                    WriteGpioHiOe(operation, value);
                    break;
            }
        }

        protected static uint Apply(uint current, GpioOperation operation, uint value)
        {
            switch (operation)
            {
                case GpioOperation.Xor: return current ^ value;
                case GpioOperation.Set: return current | value;
                case GpioOperation.Clear: return current & ~value;
                default: return value;
            }
        }

        // HI GPIO bank: RP2350 keeps values without pins, RP2040 drives the QSPI bank.
        protected abstract uint ReadGpioHiOut();
        protected abstract uint ReadGpioHiIn();
        protected abstract uint ReadGpioHiOe();
        protected abstract void WriteGpioHiOut(GpioOperation operation, uint value);
        protected abstract void WriteGpioHiOe(GpioOperation operation, uint value);

        private void DefineFifoRegisters()
        {
            // each core reads from its own FIFO and writes to the other core's one
            Registers.FIFO_ST.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[CurrentCore()].Count != 0; } }, name: "VLD")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[1 - CurrentCore()].Count < fifoDepth; } }, name: "RDY")
                .WithFlag(2, FieldMode.Read | FieldMode.WriteOneToClear,
                    valueProviderCallback: _ => fifoStatus[CurrentCore()].Wof,
                    writeCallback: (_, value) => { if (value) ClearFifoError(wof: true); },
                    name: "WOF")
                .WithFlag(3, FieldMode.Read | FieldMode.WriteOneToClear,
                    valueProviderCallback: _ => fifoStatus[CurrentCore()].Roe,
                    writeCallback: (_, value) => { if (value) ClearFifoError(wof: false); },
                    name: "ROE")
                .WithReservedBits(4, 28);

            Registers.FIFO_WR.Define(this)
                .WithValueField(0, 32, FieldMode.Write, writeCallback: (_, value) => WriteFifo((uint)value), name: "FIFO_WR");

            Registers.FIFO_RD.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ReadFifo(), name: "FIFO_RD");
        }

        private void WriteFifo(uint value)
        {
            var core = CurrentCore();
            var target = 1 - core;
            lock (sync)
            {
                if (fifo[target].Count < fifoDepth)
                {
                    fifo[target].Enqueue(value);
                }
                else
                {
                    fifoStatus[core].Wof = true;
                }
                UpdateInterrupts(core);
                UpdateInterrupts(target);
            }
        }

        private uint ReadFifo()
        {
            var core = CurrentCore();
            lock (sync)
            {
                uint value = 0;
                if (fifo[core].Count != 0)
                {
                    value = fifo[core].Dequeue();
                }
                else
                {
                    fifoStatus[core].Roe = true;
                }
                UpdateInterrupts(core);
                return value;
            }
        }

        private void ClearFifoError(bool wof)
        {
            var core = CurrentCore();
            lock (sync)
            {
                if (wof)
                {
                    fifoStatus[core].Wof = false;
                }
                else
                {
                    fifoStatus[core].Roe = false;
                }
                UpdateInterrupts(core);
            }
        }

        private void DefineSpinlockRegisters()
        {
            Registers.SPINLOCK_ST.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ =>
                {
                    lock (sync)
                    {
                        uint state = 0;
                        for (var i = 0; i < spinlocks.Length; ++i)
                        {
                            state |= spinlocks[i] ? 1u << i : 0;
                        }
                        return state;
                    }
                }, name: "SPINLOCK_ST");

            for (var i = 0; i < NumberOfSpinlocks; ++i)
            {
                var id = i;
                RegistersCollection.DefineRegister((long)Registers.SPINLOCK0 + 4 * id)
                    .WithValueField(0, 32,
                        valueProviderCallback: _ =>
                        {
                            lock (sync)
                            {
                                if (!spinlocks[id])
                                {
                                    spinlocks[id] = true;
                                    return 1u << id;
                                }
                                return 0;
                            }
                        },
                        writeCallback: (_, __) =>
                        {
                            lock (sync)
                            {
                                spinlocks[id] = false;
                            }
                        },
                        name: "SPINLOCK" + id);
            }
        }

        protected void ReleaseSpinlock(int id)
        {
            lock (sync)
            {
                spinlocks[id] = false;
            }
        }

        protected virtual void UpdateInterrupts(int core)
        {
            fifoIrq[core].Set(fifo[core].Count != 0 || fifoStatus[core].Wof || fifoStatus[core].Roe);
        }

        protected const int NumberOfCores = 2;
        protected const int NumberOfSpinlocks = 32;

        protected readonly RpGpioBase gpio;
        protected readonly int fifoDepth;
        protected readonly Queue<uint>[] fifo;
        protected readonly FifoStatus[] fifoStatus;
        protected readonly bool[] spinlocks;
        protected readonly GPIO[] fifoIrq;
        private readonly uint[] validBitsByRegister = new uint[(int)GpioRegister.InHi + 1];
        protected readonly object sync = new object();

        public enum GpioRegister
        {
            OutLo,
            OutHi,
            OeLo,
            OeHi,
            InLo,
            InHi,
        }

        public enum GpioOperation
        {
            Put,
            Xor,
            Set,
            Clear,
        }

        private enum Registers
        {
            CPUID = 0x00,
            GPIO_IN = 0x04,
            GPIO_HI_IN = 0x08,
            FIFO_ST = 0x50,
            FIFO_WR = 0x54,
            FIFO_RD = 0x58,
            SPINLOCK_ST = 0x5c,
            SPINLOCK0 = 0x100,
        }
    }
}
