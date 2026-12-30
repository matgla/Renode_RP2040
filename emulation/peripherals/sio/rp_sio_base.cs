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
        protected RpSioBase(Machine machine, ulong address, RpGpioBase gpio, int fifoDepth, bool anyWriteClearsFifoErrors) : base(machine)
        {
            _ = address; // kept for the REPL, registration uses Size
            this.gpio = gpio;
            this.fifoDepth = fifoDepth;
            this.anyWriteClearsFifoErrors = anyWriteClearsFifoErrors;
            fifo = new[] { new Queue<uint>(), new Queue<uint>() };
            fifoStatus = new[] { new FifoStatus(), new FifoStatus() };
            spinlocks = new bool[NumberOfSpinlocks];
            fifoIrq = new[] { new GPIO(), new GPIO() };
            gpioOut = new uint[2];
            gpioOe = new uint[2];
            for (var i = 0; i < validBitsByRegister.Length; ++i)
            {
                validBitsByRegister[i] = 0xffffffff;
            }
            gpio.SubscribeOnFunctionChange(OnFunctionChange);
        }

        // A pin that gets the SIO function takes the stored OE and the stored OUT
        // level. Called from RpGpioBase, which has already set
        // peripheralOutputEnable to its reset value.
        private void OnFunctionChange(int pin, RpGpioFunction function)
        {
            if (function != RpGpioFunction.SIO || pin >= 32)
            {
                return;
            }
            lock (sync)
            {
                var bit = 1u << pin;
                if ((gpioOe[0] & bit) != 0)
                {
                    gpio.SetOutputEnableBitset(bit, RpGpioFunction.SIO);
                }
                else
                {
                    gpio.ClearOutputEnableBitset(bit, RpGpioFunction.SIO);
                }
                // Also with OE = 0, OEOVER or OE may turn the output on later
                if ((gpioOut[0] & bit) != 0)
                {
                    gpio.SetGpioBitset(bit, RpGpioFunction.SIO);
                }
                else
                {
                    gpio.ClearGpioBitset(bit, RpGpioFunction.SIO);
                }
            }
        }

        public override void Reset()
        {
            base.Reset();
            lock (sync)
            {
                gpioOut[0] = 0;
                gpioOut[1] = 0;
                gpioOe[0] = 0;
                gpioOe[1] = 0;
                gpio.ClearOutputEnableBitset(gpio.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
                gpio.ClearGpioBitset(gpio.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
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

        // GPIO access shared by SIO registers and GPIO coprocessor.
        // OUT and OE read back the last written value, not the pin state (B13, B14);
        // only IN reflects the pins.
        public uint ReadGpio(GpioRegister register)
        {
            switch (register)
            {
                case GpioRegister.OutLo:
                    return gpioOut[0];
                case GpioRegister.OeLo:
                    return gpioOe[0];
                case GpioRegister.OutHi:
                    return gpioOut[1];
                case GpioRegister.OeHi:
                    return gpioOe[1];
                case GpioRegister.InLo:
                    return gpio.GetGpioStateBitmap();
                case GpioRegister.InHi:
                    return ReadGpioHiIn();
                default:
                    return 0;
            }
        }

        public void WriteGpio(GpioRegister register, GpioOperation operation, uint value)
        {
            value &= validBitsByRegister[(int)register];
            var isHi = register == GpioRegister.OutHi || register == GpioRegister.OeHi;
            var isOe = register == GpioRegister.OeLo || register == GpioRegister.OeHi;
            var bank = isHi ? 1 : 0;
            var values = isOe ? gpioOe : gpioOut;

            // The GPIO coprocessor does not go through the bus, so both cores can be here at once
            lock (sync)
            {
                var oldValue = values[bank];
                var newValue = Apply(oldValue, operation, value);
                values[bank] = newValue;

                // Put drives every pin again, the pin may differ from the previously stored value
                var touched = operation == GpioOperation.Put ? validBitsByRegister[(int)register] : value;
                var setMask = newValue & touched;
                var clearMask = ~newValue & touched;

                if (!isHi)
                {
                    // Only pins with the SIO function are affected; other pins keep
                    // the peripheral output enable of their own function.
                    var sioPins = (uint)gpio.GetFunctionBitmask(RpGpioFunction.SIO);
                    setMask &= sioPins;
                    clearMask &= sioPins;
                    if (isOe)
                    {
                        gpio.SetOutputEnableBitset(setMask, RpGpioFunction.SIO);
                        gpio.ClearOutputEnableBitset(clearMask, RpGpioFunction.SIO);
                        // A pin whose OE goes to 1 takes its stored OUT level
                        var enabled = setMask & ~oldValue;
                        if (enabled != 0)
                        {
                            gpio.ClearGpioBitset(~gpioOut[bank] & enabled, RpGpioFunction.SIO);
                            gpio.SetGpioBitset(gpioOut[bank] & enabled, RpGpioFunction.SIO);
                        }
                    }
                    else
                    {
                        // SetGpioBitset signals OperationDone, so it has to be the last one
                        gpio.ClearGpioBitset(clearMask, RpGpioFunction.SIO);
                        gpio.SetGpioBitset(setMask, RpGpioFunction.SIO);
                    }
                }
                else if (isOe)
                {
                    DriveGpioHiOe(setMask, clearMask, setMask & ~oldValue);
                }
                else
                {
                    DriveGpioHiOut(setMask, clearMask);
                }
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
        protected abstract uint ReadGpioHiIn();
        protected abstract void DriveGpioHiOut(uint setMask, uint clearMask);
        // enabledMask: pins whose OE goes 0 -> 1, they take the stored OUT level
        protected abstract void DriveGpioHiOe(uint setMask, uint clearMask, uint enabledMask);

        private void DefineFifoRegisters()
        {
            // The register tables of both chips type WOF and ROE as write-one-to-clear, the text says
            // that writing any value clears them (Q2). On RP2350 any write clears both flags, measured
            // with tests/hardware/sio_questions. RP2040 is not measured and follows the table.
            // each core reads from its own FIFO and writes to the other core's one
            Registers.FIFO_ST.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[CurrentCore()].Count != 0; } }, name: "VLD")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[1 - CurrentCore()].Count < fifoDepth; } }, name: "RDY")
                .WithFlag(2, FieldMode.Read, valueProviderCallback: _ => fifoStatus[CurrentCore()].Wof, name: "WOF")
                .WithFlag(3, FieldMode.Read, valueProviderCallback: _ => fifoStatus[CurrentCore()].Roe, name: "ROE")
                .WithReservedBits(4, 28)
                .WithWriteCallback((_, value) => ClearFifoErrors(
                    wof: anyWriteClearsFifoErrors || (value & 0x4) != 0,
                    roe: anyWriteClearsFifoErrors || (value & 0x8) != 0));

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

        private void ClearFifoErrors(bool wof, bool roe)
        {
            var core = CurrentCore();
            lock (sync)
            {
                if (wof)
                {
                    fifoStatus[core].Wof = false;
                }
                if (roe)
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
        private readonly bool anyWriteClearsFifoErrors;
        protected readonly Queue<uint>[] fifo;
        protected readonly FifoStatus[] fifoStatus;
        protected readonly bool[] spinlocks;
        protected readonly GPIO[] fifoIrq;
        // Written OUT and OE values, index 0 = LO bank, 1 = HI bank
        protected readonly uint[] gpioOut;
        protected readonly uint[] gpioOe;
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
