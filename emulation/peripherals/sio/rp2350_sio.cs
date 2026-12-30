/**
 * rp2350_sio.cs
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
    // RP2350 single-cycle IO: CPUID, GPIO, inter-core FIFOs, spinlocks and doorbells.
    // Not modelled: interpolators, TMDS encoder, RISC-V MTIME/soft IRQ, GPIO32-47 (RP2350B).
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350SIO : RP2040PeripheralBase, IKnownSize
    {
        public RP2350SIO(Machine machine, RP2350GPIO gpio, ulong address) : base(machine, address)
        {
            this.gpio = gpio;
            fifo = new[] { new Queue<uint>(), new Queue<uint>() };
            fifoStatus = new[] { new FifoStatus(), new FifoStatus() };
            doorbells = new uint[NumberOfCores];
            spinlocks = new int[NumberOfSpinlocks];
            FifoIRQ = new[] { new GPIO(), new GPIO() };
            DoorbellIRQ = new[] { new GPIO(), new GPIO() };
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            gpioHiOut = 0;
            gpioHiOe = 0;
            lock (sync)
            {
                for (var i = 0; i < NumberOfCores; ++i)
                {
                    fifo[i].Clear();
                    fifoStatus[i].Roe = false;
                    fifoStatus[i].Wof = false;
                    doorbells[i] = 0;
                    UpdateInterrupts(i);
                }
                for (var i = 0; i < spinlocks.Length; ++i)
                {
                    spinlocks[i] = 0;
                }
            }
        }

        public long Size => 0x1000;

        public GPIO Core0FifoIRQ => FifoIRQ[0];
        public GPIO Core1FifoIRQ => FifoIRQ[1];
        public GPIO Core0DoorbellIRQ => DoorbellIRQ[0];
        public GPIO Core1DoorbellIRQ => DoorbellIRQ[1];

        private int CurrentCore()
        {
            return machine.SystemBus.GetCPUSlot(machine.SystemBus.GetCurrentCPU());
        }

        private void DefineRegisters()
        {
            Registers.CPUID.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => (ulong)CurrentCore(), name: "CPUID");

            DefineGpioRegisters();
            DefineFifoRegisters();
            DefineSpinlockRegisters();
            DefineDoorbellRegisters();

            Registers.PERI_NONSEC.Define(this)
                .WithFlag(0, name: "INTERP0")
                .WithFlag(1, name: "INTERP1")
                .WithReservedBits(2, 3)
                .WithFlag(5, name: "TMDS")
                .WithReservedBits(6, 26);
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
                case GpioRegister.InHi:
                    return gpioHiOut;
                case GpioRegister.OeHi:
                    return gpioHiOe;
                default:
                    return 0;
            }
        }

        public void WriteGpio(GpioRegister register, GpioOperation operation, uint value)
        {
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
                // GPIO32-47, USB and QSPI pins, values are kept but don't drive any pin
                case GpioRegister.OutHi:
                    gpioHiOut = Apply(gpioHiOut, operation, value);
                    break;
                case GpioRegister.OeHi:
                    gpioHiOe = Apply(gpioHiOe, operation, value);
                    break;
            }
        }

        private static uint Apply(uint current, GpioOperation operation, uint value)
        {
            switch (operation)
            {
                case GpioOperation.Xor: return current ^ value;
                case GpioOperation.Set: return current | value;
                case GpioOperation.Clear: return current & ~value;
                default: return value;
            }
        }

        private void DefineGpioRegisters()
        {
            Registers.GPIO_IN.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ReadGpio(GpioRegister.InLo), name: "GPIO_IN");
            Registers.GPIO_HI_IN.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ReadGpio(GpioRegister.InHi), name: "GPIO_HI_IN");

            // OUT, HI_OUT, OUT_SET, HI_OUT_SET... interleave lo and hi registers
            var operations = new[] { GpioOperation.Put, GpioOperation.Set, GpioOperation.Clear, GpioOperation.Xor };
            DefineGpioRegisterBlock(Registers.GPIO_OUT, GpioRegister.OutLo, GpioRegister.OutHi, operations, "OUT");
            DefineGpioRegisterBlock(Registers.GPIO_OE, GpioRegister.OeLo, GpioRegister.OeHi, operations, "OE");
        }

        private void DefineGpioRegisterBlock(Registers first, GpioRegister lo, GpioRegister hi, GpioOperation[] operations, string name)
        {
            for (var i = 0; i < operations.Length; ++i)
            {
                var operation = operations[i];
                var suffix = operation == GpioOperation.Put ? "" : "_" + operation.ToString().ToUpper();
                foreach (var register in new[] { lo, hi })
                {
                    var target = register;
                    var offset = (long)first + i * 8 + (register == hi ? 4 : 0);
                    var field = RegistersCollection.DefineRegister(offset);
                    var registerName = "GPIO_" + (register == hi ? "HI_" : "") + name + suffix;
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
        }

        private void DefineFifoRegisters()
        {
            // each core reads from its own FIFO and writes to the other core's one
            Registers.FIFO_ST.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[CurrentCore()].Count != 0; } }, name: "VLD")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => { lock (sync) { return fifo[1 - CurrentCore()].Count < FifoDepth; } }, name: "RDY")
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
                if (fifo[target].Count < FifoDepth)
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
                            state |= spinlocks[i] != 0 ? 1u << i : 0;
                        }
                        return state;
                    }
                }, name: "SPINLOCK_ST");

            for (var i = 0; i < NumberOfSpinlocks; ++i)
            {
                var id = i;
                // 0 means free, otherwise owner is core number + 1
                RegistersCollection.DefineRegister((long)Registers.SPINLOCK0 + 4 * id)
                    .WithValueField(0, 32,
                        valueProviderCallback: _ =>
                        {
                            var owner = CurrentCore() + 1;
                            lock (sync)
                            {
                                if (spinlocks[id] == 0)
                                {
                                    spinlocks[id] = owner;
                                    return 1u << id;
                                }
                                return 0;
                            }
                        },
                        writeCallback: (_, __) =>
                        {
                            lock (sync)
                            {
                                spinlocks[id] = 0;
                            }
                        },
                        name: "SPINLOCK" + id);
            }
        }

        private void DefineDoorbellRegisters()
        {
            // write to OUT rings doorbells of the other core, IN holds doorbells of current core
            Registers.DOORBELL_OUT_SET.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(1 - CurrentCore(), set: (uint)value),
                    valueProviderCallback: _ => doorbells[1 - CurrentCore()], name: "DOORBELL_OUT_SET")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_OUT_CLR.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(1 - CurrentCore(), clear: (uint)value),
                    valueProviderCallback: _ => doorbells[1 - CurrentCore()], name: "DOORBELL_OUT_CLR")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_IN_SET.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(CurrentCore(), set: (uint)value),
                    valueProviderCallback: _ => doorbells[CurrentCore()], name: "DOORBELL_IN_SET")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_IN_CLR.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(CurrentCore(), clear: (uint)value),
                    valueProviderCallback: _ => doorbells[CurrentCore()], name: "DOORBELL_IN_CLR")
                .WithReservedBits(8, 24);
        }

        private void ModifyDoorbells(int core, uint set = 0, uint clear = 0)
        {
            lock (sync)
            {
                doorbells[core] = (doorbells[core] | set) & ~clear;
                UpdateInterrupts(core);
            }
        }

        private void UpdateInterrupts(int core)
        {
            FifoIRQ[core].Set(fifo[core].Count != 0 || fifoStatus[core].Wof || fifoStatus[core].Roe);
            DoorbellIRQ[core].Set(doorbells[core] != 0);
        }

        private readonly RP2350GPIO gpio;
        private readonly Queue<uint>[] fifo;
        private readonly FifoStatus[] fifoStatus;
        private readonly uint[] doorbells;
        private readonly int[] spinlocks;
        private readonly GPIO[] FifoIRQ;
        private readonly GPIO[] DoorbellIRQ;
        private readonly object sync = new object();
        private uint gpioHiOut;
        private uint gpioHiOe;

        private const int NumberOfCores = 2;
        private const int NumberOfSpinlocks = 32;
        private const int FifoDepth = 4;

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
            GPIO_OUT = 0x10,
            GPIO_OE = 0x30,
            FIFO_ST = 0x50,
            FIFO_WR = 0x54,
            FIFO_RD = 0x58,
            SPINLOCK_ST = 0x5c,
            SPINLOCK0 = 0x100,
            DOORBELL_OUT_SET = 0x180,
            DOORBELL_OUT_CLR = 0x184,
            DOORBELL_IN_SET = 0x188,
            DOORBELL_IN_CLR = 0x18c,
            PERI_NONSEC = 0x190,
        }
    }
}
