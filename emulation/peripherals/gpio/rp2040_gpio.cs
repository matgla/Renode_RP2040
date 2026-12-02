/**
 * rp2040_gpio.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.GPIOPort
{

    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2040GPIO : BaseGPIOPort, IRP2040Peripheral, IDoubleWordPeripheral, IGPIOReceiver, IKnownSize
    {
        public RP2040GPIO(IMachine machine, int numberOfPins, int numberOfCores, ulong address) : base(machine, numberOfPins)
        {
            functionSelectCallbacks = new List<Action<int, GpioFunction>>();
            NumberOfPins = numberOfPins;
            this.numberOfCores = numberOfCores;
            registers = CreateRegisters();
            functionSelect = new int[NumberOfPins];
            ReevaluatePioActions = new List<Action<uint>>();
            pullDown = new bool[NumberOfPins];
            pullUp = new bool[NumberOfPins];
            outputEnableOverride = new OutputEnableOverride[NumberOfPins];
            forcedOutputDisableMap = new bool[NumberOfPins];
            outputOverride = new OutputOverride[NumberOfPins];
            peripheralDrive = new PeripheralDrive[NumberOfPins];

            edgeHighState = new bool[NumberOfPins];
            edgeLowState = new bool[NumberOfPins];
            irqProc = new GpioIrqEnableState[numberOfCores, NumberOfPins];
            irqForced = new GpioIrqEnableState[numberOfCores, NumberOfPins];

            OperationDone = new GPIO();
            IRQ = new GPIO[numberOfCores];
            for (int i = 0; i < numberOfCores; ++i)
            {
                IRQ[i] = new GPIO();
            }

            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));

            pinMapping = CreatePinMapping();

            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            stateBitmap = 0;
            for (int i = 0; i < NumberOfPins; ++i)
            {
                functionSelect[i] = FunctionSelectNull;
                pullDown[i] = true;
                pullUp[i] = false;
                outputEnableOverride[i] = OutputEnableOverride.Peripheral;
                forcedOutputDisableMap[i] = false;
                outputOverride[i] = OutputOverride.Peripheral;
                peripheralDrive[i] = PeripheralDrive.None;
                edgeLowState[i] = false;
                edgeHighState[i] = false;

                for (int c = 0; c < numberOfCores; ++c)
                {
                    irqProc[c, i].EdgeHigh = false;
                    irqProc[c, i].EdgeLow = false;
                    irqProc[c, i].LevelHigh = false;
                    irqProc[c, i].LevelLow = false;
                    irqForced[c, i] = new GpioIrqEnableState();
                    IRQ[c].Unset();
                }

            }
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

        private bool IsPinOutput(int pin)
        {
            return forcedOutputDisableMap[pin] == false && outputEnableOverride[pin] != OutputEnableOverride.Disable;
        }

        public void SubscribeOnFunctionChange(Action<int, GpioFunction> callback)
        {
            functionSelectCallbacks.Add(callback);
        }

        public IGPIO GetGpio(int id)
        {
            return Connections[id];
        }

        public enum GpioFunction
        {
            SPI0_RX,
            SPI0_CSN,
            SPI0_SCK,
            SPI0_TX,
            SPI1_RX,
            SPI1_CSN,
            SPI1_SCK,
            SPI1_TX,
            UART0_TX,
            UART0_RX,
            UART0_CTS,
            UART0_RTS,
            UART1_TX,
            UART1_RX,
            UART1_CTS,
            UART1_RTS,
            I2C0_SDA,
            I2C0_SCL,
            I2C1_SDA,
            I2C1_SCL,
            PWM0_A,
            PWM0_B,
            PWM1_A,
            PWM1_B,
            PWM2_A,
            PWM2_B,
            PWM3_A,
            PWM3_B,
            PWM4_A,
            PWM4_B,
            PWM5_A,
            PWM5_B,
            PWM6_A,
            PWM6_B,
            PWM7_A,
            PWM7_B,
            SIO,
            PIO0,
            PIO1,
            CLOCK_GPIN0,
            CLOCK_GPIN1,
            CLOCK_GPOUT0,
            CLOCK_GPOUT1,
            CLOCK_GPOUT2,
            CLOCK_GPOUT3,
            USB_OVCUR_DET,
            USB_VBUS_DET,
            USB_VBUS_EN,
            NONE
        };

        // GPIO function table (RP2040 datasheet, 2.19.2): column F1..F9 is selected by FUNCSEL 1..9
        private static GpioFunction[,] CreatePinMapping()
        {
            var mapping = new GpioFunction[NumberOfBank0Pins, 9];
            for (int pin = 0; pin < NumberOfBank0Pins; ++pin)
            {
                // SPI: blocks of 8 pins alternate SPI0/SPI1, RX/CSn/SCK/TX repeat every 4 pins
                var spi = (pin / 8) % 2;
                mapping[pin, 0] = Function("SPI{0}_{1}", spi, new[] { "RX", "CSN", "SCK", "TX" }[pin % 4]);
                // UART: groups of 4 pins; UART0 on 0-3, 12-19, 28-29, UART1 on 4-11, 20-27
                var uart = (pin < 4 || (pin >= 12 && pin < 20) || pin >= 28) ? 0 : 1;
                mapping[pin, 1] = Function("UART{0}_{1}", uart, new[] { "TX", "RX", "CTS", "RTS" }[pin % 4]);
                // I2C: pairs of pins alternate I2C0/I2C1, SDA on even, SCL on odd pins
                mapping[pin, 2] = Function("I2C{0}_{1}", (pin / 2) % 2, pin % 2 == 0 ? "SDA" : "SCL");
                // PWM: slice (pin / 2) % 8, channel A on even, B on odd pins
                mapping[pin, 3] = Function("PWM{0}_{1}", (pin / 2) % 8, pin % 2 == 0 ? "A" : "B");
                mapping[pin, 4] = GpioFunction.SIO;
                mapping[pin, 5] = GpioFunction.PIO0;
                mapping[pin, 6] = GpioFunction.PIO1;
                mapping[pin, 7] = GpioFunction.NONE;
                mapping[pin, 8] = new[] { GpioFunction.USB_OVCUR_DET, GpioFunction.USB_VBUS_DET, GpioFunction.USB_VBUS_EN }[pin % 3];
            }

            // Clock inputs/outputs exist only on GPIO20-25
            mapping[20, 7] = GpioFunction.CLOCK_GPIN0;
            mapping[21, 7] = GpioFunction.CLOCK_GPOUT0;
            mapping[22, 7] = GpioFunction.CLOCK_GPIN1;
            mapping[23, 7] = GpioFunction.CLOCK_GPOUT1;
            mapping[24, 7] = GpioFunction.CLOCK_GPOUT2;
            mapping[25, 7] = GpioFunction.CLOCK_GPOUT3;
            return mapping;
        }

        private static GpioFunction Function(string format, int block, string signal)
        {
            return (GpioFunction)Enum.Parse(typeof(GpioFunction), string.Format(format, block, signal));
        }

        private GpioFunction GetFunction(int pin)
        {
            // temporary check for QSPI GPIO, provide this by flag
            if (NumberOfPins == 6)
            {
                return GpioFunction.NONE;
            }

            if (functionSelect[pin] == 0 || functionSelect[pin] > 9)
            {
                return GpioFunction.NONE;
            }

            return pinMapping[pin, functionSelect[pin] - 1];
        }

        private void EvaluatePinInterconnections(int[] previous)
        {
            for (int i = 0; i < NumberOfPins; ++i)
            {
                if (previous[i] != functionSelect[i])
                {
                    this.NoisyLog("GPIO{0}: has function: {1}", i, GetFunction(i));
                    foreach (var action in functionSelectCallbacks)
                    {
                        action(i, GetFunction(i));
                    }
                }
            }
        }

        private void SetPinAccordingToPulls(int pin)
        {
            if (pullDown[pin] == true)
            {
                DriveLevel(pin, false);
            }
            if (pullUp[pin] == true)
            {
                DriveLevel(pin, true);
            }
        }

        private DoubleWordRegisterCollection CreateRegisters()
        {
            var registersMap = new Dictionary<long, DoubleWordRegister>();
            // That's true for both GPIO and QSPI GPIO
            // 0x00 + 0x8 * i = STATUSES
            // 0x04 + 0x8 * i = CTRL
            // NumberOfPins * 0x8 = INTR0

            for (int p = 0; p < NumberOfPins; ++p)
            {
                int i = p;

                registersMap[i * 8] = new DoubleWordRegister(this)
                    .WithReservedBits(0, 8)
                    .WithFlag(8, FieldMode.Read,
                        valueProviderCallback: _ => State[i],
                        name: "GPIO" + i + "_STATUS_OUTFROMPERI")
                    .WithFlag(9, FieldMode.Read,
                        valueProviderCallback: _ => State[i],
                        name: "GPIO" + i + "_STATUS_OUTTOPAD")
                    .WithReservedBits(10, 2)
                    .WithFlag(12, FieldMode.Read,
                        valueProviderCallback: _ => IsPinOutput(i),
                        name: "GPIO" + i + "_STATUS_OEFROMPERI")
                    .WithFlag(13, FieldMode.Read,
                        valueProviderCallback: _ => IsPinOutput(i),
                        name: "GPIO" + i + "_STATUS_OETOPAD")
                    .WithReservedBits(14, 3)
                    .WithFlag(17, FieldMode.Read,
                        valueProviderCallback: _ => State[i],
                        name: "GPIO" + i + "_STATUS_INFROMPAD")
                    .WithReservedBits(18, 1)
                    .WithFlag(19, FieldMode.Read,
                        valueProviderCallback: _ => State[i],
                        name: "GPIO" + i + "_STATUS_INTOPERI")
                    .WithReservedBits(20, 4)
                    .WithFlag(24, FieldMode.Read,
                        valueProviderCallback: _ => PinRawInterrupts(i) != 0,
                        name: "GPIO" + i + "_STATUS_IRQFROMPAD")
                    .WithReservedBits(25, 1)
                    .WithFlag(26, FieldMode.Read,
                        valueProviderCallback: _ => Enumerable.Range(0, numberOfCores).Any(c => PinInterruptStatus(c, i) != 0),
                        name: "GPIO" + i + "_STATUS_IRQTOPROC")
                    .WithReservedBits(27, 5);

                registersMap[i * 8 + 0x04] = new DoubleWordRegister(this)
                    .WithValueField(0, 5, FieldMode.Read | FieldMode.Write,
                        valueProviderCallback: _ =>
                        {
                            return (ulong)functionSelect[i];
                        },
                        writeCallback: (_, value) =>
                        {
                            int[] oldFunctions = new int[NumberOfConnections];
                            functionSelect.CopyTo(oldFunctions, 0);
                            functionSelect[i] = (int)value;
                            EvaluatePinInterconnections(oldFunctions);
                        },
                        name: "GPIO" + i + "_CTRL_FUNCSEL")
                    .WithReservedBits(5, 3)
                    .WithValueField(8, 2,
                        valueProviderCallback: _ =>
                        {
                            return (ulong)outputOverride[i];
                        },
                        writeCallback: (_, value) =>
                        {
                            outputOverride[i] = (OutputOverride)value;
                            this.Log(LogLevel.Noisy, "Setting GPIO{0} output override to: {1}", i, value);
                            if (outputOverride[i] == OutputOverride.Peripheral || outputOverride[i] == OutputOverride.InversePeripheral)
                            {
                                // left the job for a peripheral
                                return;
                            }

                            if (IsPinOutput(i))
                            {
                                if (outputOverride[i] == OutputOverride.Low)
                                {
                                    WritePin(i, false, GetFunction(i));
                                }
                                else if (outputOverride[i] == OutputOverride.High)
                                {
                                    WritePin(i, true, GetFunction(i));
                                }
                            }
                            else
                            {
                                SetPinAccordingToPulls(i);
                            }
                        },
                        name: "GPIO" + i + "_CTRL_OUTOVER")
                    .WithReservedBits(10, 2)
                    .WithValueField(12, 2,
                        valueProviderCallback: _ =>
                        {
                            return (ulong)outputEnableOverride[i];
                        },
                        writeCallback: (_, value) =>
                        {
                            this.Log(LogLevel.Noisy, "Setting GPIO{0} output enable override to: {1}", i, value);
                            outputEnableOverride[i] = (OutputEnableOverride)value;
                            switch (value)
                            {
                                case 0:
                                case 1:
                                    {
                                        // let a peripheral enable output
                                        break;
                                    }
                                case 2:
                                    {
                                        SetPinAccordingToPulls(i);
                                        break;
                                    }
                                case 3:
                                    {
                                        WritePin(i, outputOverride[i] == OutputOverride.High, GetFunction(i));
                                        break;
                                    }
                            }
                        },
                        name: "GPIO" + i + "_CTRL_OEOVER")
                    .WithReservedBits(14, 2)
                    .WithValueField(16, 2, name: "GPIO" + i + "_CTRL_INOVER")
                    .WithReservedBits(18, 10)
                    .WithValueField(28, 2, name: "GPIO" + i + "_CTRL_IRQOVER")
                    .WithReservedBits(30, 2);
            }

            // Layout (RP2040 datasheet, IO_BANK0/IO_QSPI): INTR (raw, shared by both cores), then INTE/INTF/INTS for
            // PROC0, PROC1 and DORMANT_WAKE, each bank 8 pins (4 bits per pin) per register
            int numberOfIntRegisters = (int)Math.Ceiling((decimal)NumberOfPins / 8);
            int bankSize = numberOfIntRegisters * 4;
            int intr = NumberOfPins * 8;
            for (int p = 0; p < numberOfIntRegisters; ++p)
            {
                int startingPin = p * 8;
                registersMap[intr + p * 4] = new DoubleWordRegister(this)
                    .WithValueField(0, 32, valueProviderCallback: _ => BuildRawInterrupts(startingPin),
                        writeCallback: (_, value) =>
                        {
                            // Edge events are write-1-to-clear, level events follow the pin and cannot be cleared
                            ClearEdgeInterrupts(startingPin, value);
                            UpdateInterrupts();
                        }, name: "INTR" + p);
            }

            for (int core = 0; core < numberOfCores; ++core)
            {
                int c = core;
                int inte = intr + bankSize + c * 3 * bankSize;
                for (int p = 0; p < numberOfIntRegisters; ++p)
                {
                    int startingPin = p * 8;
                    registersMap[inte + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, valueProviderCallback: _ => GetInterruptBits(irqProc, c, startingPin),
                            writeCallback: (_, value) =>
                            {
                                SetInterruptBits(irqProc, c, startingPin, value);
                                UpdateInterrupts();
                            }, name: "PROC" + c + "_INTE" + p);
                    registersMap[inte + bankSize + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, valueProviderCallback: _ => GetInterruptBits(irqForced, c, startingPin),
                            writeCallback: (_, value) =>
                            {
                                SetInterruptBits(irqForced, c, startingPin, value);
                                UpdateInterrupts();
                            }, name: "PROC" + c + "_INTF" + p);
                    registersMap[inte + 2 * bankSize + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => BuildInterruptStatus(c, startingPin),
                            name: "PROC" + c + "_INTS" + p);
                }
            }

            // Dormant wake is not modelled; the registers are kept as plain storage at their datasheet offsets
            int dormantWakeInte = intr + bankSize + numberOfCores * 3 * bankSize;
            for (int p = 0; p < numberOfIntRegisters * 3; ++p)
            {
                registersMap[dormantWakeInte + p * 4] = new DoubleWordRegister(this)
                    .WithValueField(0, 32, name: "DORMANT_WAKE_" + p);
            }

            return new DoubleWordRegisterCollection(this, registersMap);
        }

        public bool GetPullDown(int pin)
        {
            return pullDown[pin];
        }

        public bool GetPullUp(int pin)
        {
            return pullUp[pin];
        }

        // Pulls set the pin level only when they get enabled. A pad register write rewrites every pull bit, and re-applying an
        // unchanged pull on each write (e.g. gpio_set_function's IE/OD masked write) would override a level driven from outside.
        public void SetPullDown(int pin, bool state)
        {
            var enabled = state && !pullDown[pin];
            pullDown[pin] = state;
            if (enabled)
            {
                DriveLevel(pin, false);
            }
        }

        public void SetPullUp(int pin, bool state)
        {
            var enabled = state && !pullUp[pin];
            pullUp[pin] = state;
            if (enabled)
            {
                DriveLevel(pin, true);
            }
        }

        public void SetPinOutput(int pin, bool state)
        {
            outputEnableOverride[pin] = state ? OutputEnableOverride.Enable : OutputEnableOverride.Disable;
        }

        // Disable from PADS has greater priority than from GPIO
        public bool IsPinOutputForcedDisabled(int pin)
        {
            return forcedOutputDisableMap[pin];
        }

        public void ForcePinOutputDisable(int pin, bool state)
        {
            forcedOutputDisableMap[pin] = state;
        }

        public bool GetGpioState(uint number)
        {
            return State[number];
        }

        public uint GetGpioStateBitmap()
        {
            lock (State)
            {
                return stateBitmap;
            }
        }

        public void SetGpioBitmap(ulong bitmap, GpioFunction peri)
        {
            lock (State)
            {
                ulong changed = bitmap ^ stateBitmap;
                while (changed != 0)
                {
                    int i = TrailingZeroCount(changed);
                    if (i >= NumberOfPins) break;
                    WritePin(i, (bitmap & (1UL << i)) != 0, peri);
                    changed &= changed - 1;
                }
                OperationDone.Toggle();
            }
        }

        public void SetGpioBitset(ulong bitset, GpioFunction peri, ulong bitmask = 0xfffffff)
        {
            lock (State)
            {
                ulong masked = bitset & bitmask;
                while (masked != 0)
                {
                    int i = TrailingZeroCount(masked);
                    if (i >= NumberOfPins) break;
                    WritePin(i, true, peri);
                    masked &= masked - 1;
                }
                OperationDone.Toggle();
            }
        }

        public void SetPinDirectionBitset(ulong bitset, ulong bitmask = 0xffffffff)
        {
            lock (State)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    if ((bitmask & (1UL << i)) == 0) continue;

                    if ((bitset & (1UL << i)) != 0)
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Enable;
                    }
                    else
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Disable;
                    }
                }
            }
        }

        public void ClearGpioBitset(ulong bitset, GpioFunction peri)
        {
            lock (State)
            {
                ulong masked = bitset;
                while (masked != 0)
                {
                    int i = TrailingZeroCount(masked);
                    if (i >= NumberOfPins) break;
                    WritePin(i, false, peri);
                    masked &= masked - 1;
                }
            }
        }

        public void XorGpioBitset(ulong bitset, GpioFunction peri)
        {
            lock (State)
            {
                ulong masked = bitset;
                while (masked != 0)
                {
                    int i = TrailingZeroCount(masked);
                    if (i >= NumberOfPins) break;
                    WritePin(i, !State[i], peri);
                    masked &= masked - 1;
                }
            }
        }

        public void ClearOutputEnableBitset(ulong bitset, GpioFunction peri)
        {
            lock (outputEnableOverride)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    bool enable = (bitset & (1UL << i)) != 0;
                    if (outputEnableOverride[i] == OutputEnableOverride.Peripheral || outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                    {
                        if (GetFunction(i) != peri)
                        {
                            continue;
                        }

                        if (outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                        {
                            enable = !enable;
                        }
                    }


                    if (enable)
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Disable;
                    }
                }
            }
        }

        public void XorOutputEnableBitset(ulong bitset, GpioFunction peri)
        {
            lock (outputEnableOverride)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    bool state;

                    bool enable = (bitset & (1UL << i)) != 0;
                    if (outputEnableOverride[i] == OutputEnableOverride.Peripheral || outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                    {
                        if (GetFunction(i) != peri)
                        {
                            continue;
                        }

                        if (outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                        {
                            enable = !enable;
                        }
                    }

                    if (enable)
                    {
                        state = IsPinOutput(i) ^ true;
                    }
                    else
                    {
                        state = IsPinOutput(i) ^ false;
                    }
                    outputEnableOverride[i] = state ? OutputEnableOverride.Enable : OutputEnableOverride.Disable;
                }
            }
        }

        public uint GetOutputEnableBitmap()
        {
            lock (outputEnableOverride)
            {
                uint output = 0;
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    output |= Convert.ToUInt32(outputEnableOverride[i] == OutputEnableOverride.Enable) << i;
                }
                return output;
            }
        }

        public void SetOutputEnableBitmap(ulong bitmap, GpioFunction peri)
        {
            lock (outputEnableOverride)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    bool enable = (bitmap & (1UL << i)) != 0;
                    if (outputEnableOverride[i] == OutputEnableOverride.Peripheral || outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                    {
                        if (GetFunction(i) != peri)
                        {
                            continue;
                        }

                        if (outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                        {
                            enable = !enable;
                        }
                    }

                    if (enable)
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Enable;
                    }
                    else
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Disable;
                    }
                }
            }
        }

        public void SetOutputEnableBitset(ulong bitset, GpioFunction peri, ulong bitmask = 0xfffffff)
        {
            lock (outputEnableOverride)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    if ((bitmask & (1UL << i)) == 0)
                    {
                        continue;
                    }

                    bool enable = (bitset & (1UL << i)) != 0;
                    if (outputEnableOverride[i] == OutputEnableOverride.Peripheral || outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                    {
                        if (GetFunction(i) != peri)
                        {
                            continue;
                        }

                        if (outputEnableOverride[i] == OutputEnableOverride.InversePeripheral)
                        {
                            enable = !enable;
                        }
                    }

                    if (enable)
                    {
                        outputEnableOverride[i] = OutputEnableOverride.Enable;
                    }
                }
            }
        }

        public uint ReadDoubleWord(long offset)
        {
            return registers.Read(offset);
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            registers.Write(offset, value);
        }

        public override void OnGPIO(int number, bool value)
        {
            WritePin(number, value, GetFunction(number), true);
            base.OnGPIO(number, value);
        }

        // most probably may hide some bugs, but full emulation of gpio function interconnection may not be necessary in most cases
        public void WritePin(int number, bool value)
        {
            WritePin(number, value, GetFunction(number));
        }

        public void TogglePin(int number)
        {
            WritePin(number, !State[number], GetFunction(number));
        }

        public void WritePin(int number, bool value, GpioFunction peri, bool forced = false)
        {
            if (!IsPinOutput(number) && !forced)
            {
                return;
            }

            if (peripheralDrive[number] != PeripheralDrive.None && GetFunction(number) != peri)
            {
                this.Log(LogLevel.Error, "Driving GPIO from not selected peripheral, gpio configured with: {0}. Request received from: {1}", GetFunction(number), peri);
            }

            // Invert before comparing with the current level, otherwise an inverted drive is skipped as "unchanged"
            if (peripheralDrive[number] == PeripheralDrive.Inverse)
            {
                value = !value;
            }

            if (State[number] != value)
            {
                this.NoisyLog("Setting GPIO{0} to: {1}, time: {2}, from: {3}", number, value, machine.ElapsedVirtualTime.TimeElapsed, peri);
            }
            DriveLevel(number, value);
        }

        // Single path for every pin level change (drivers, pulls, overrides): updates the state, latches the edge in INTR,
        // re-evaluates the IRQ lines and propagates the level to connected receivers
        private void DriveLevel(int pin, bool value)
        {
            if (State[pin] == value)
            {
                return;
            }

            State[pin] = value;
            UpdateStateBitmap(pin, value);
            if (value)
            {
                edgeHighState[pin] = true;
            }
            else
            {
                edgeLowState[pin] = true;
            }
            UpdateInterrupts();
            Connections[pin].Set(value);
        }


        public void ReevaluatePio(uint steps)
        {
            foreach (var a in ReevaluatePioActions)
            {
                a(steps);
            }
        }

        public long Size { get { return 0x1000; } }

        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;
        public int[] functionSelect;

        public readonly int NumberOfPins;
        public GPIO[] IRQ;
        public GPIO IRQ0 => IRQ[0];
        public GPIO IRQ1 => IRQ[1];

        // Currently I have no better idea how to retrigger CPU evaluation when GPIO state changes
        // This is necessary to have synchronized PIO with System Clock
        public List<Action<uint>> ReevaluatePioActions { get; set; }
        public GPIO OperationDone { get; }

        private void UpdateStateBitmap(int pin, bool value)
        {
            var bit = 1u << pin;
            if (value)
            {
                stateBitmap |= bit;
            }
            else
            {
                stateBitmap &= ~bit;
            }
        }

        private static int TrailingZeroCount(ulong value)
        {
            if (value == 0) return 64;
            int count = 0;
            while ((value & 1UL) == 0)
            {
                count++;
                value >>= 1;
            }
            return count;
        }

        // 4 bits per pin: LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH
        private uint PinRawInterrupts(int pin)
        {
            uint ret = 0;
            ret |= !State[pin] ? 1u << 0 : 0;
            ret |= State[pin] ? 1u << 1 : 0;
            ret |= edgeLowState[pin] ? 1u << 2 : 0;
            ret |= edgeHighState[pin] ? 1u << 3 : 0;
            return ret;
        }

        private static uint PinInterruptBits(GpioIrqEnableState state)
        {
            uint ret = 0;
            ret |= state.LevelLow ? 1u << 0 : 0;
            ret |= state.LevelHigh ? 1u << 1 : 0;
            ret |= state.EdgeLow ? 1u << 2 : 0;
            ret |= state.EdgeHigh ? 1u << 3 : 0;
            return ret;
        }

        private uint PinInterruptStatus(int core, int pin)
        {
            return (PinRawInterrupts(pin) & PinInterruptBits(irqProc[core, pin])) | PinInterruptBits(irqForced[core, pin]);
        }

        private uint BuildRawInterrupts(int startingPin)
        {
            uint ret = 0;
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                ret |= PinRawInterrupts(startingPin + i) << (i * 4);
            }
            return ret;
        }

        private uint BuildInterruptStatus(int core, int startingPin)
        {
            uint ret = 0;
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                ret |= PinInterruptStatus(core, startingPin + i) << (i * 4);
            }
            return ret;
        }

        private uint GetInterruptBits(GpioIrqEnableState[,] states, int core, int startingPin)
        {
            uint ret = 0;
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                ret |= PinInterruptBits(states[core, startingPin + i]) << (i * 4);
            }
            return ret;
        }

        private void SetInterruptBits(GpioIrqEnableState[,] states, int core, int startingPin, ulong value)
        {
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                var bits = (value >> (i * 4)) & 0xf;
                states[core, startingPin + i].LevelLow = (bits & 1) != 0;
                states[core, startingPin + i].LevelHigh = (bits & 2) != 0;
                states[core, startingPin + i].EdgeLow = (bits & 4) != 0;
                states[core, startingPin + i].EdgeHigh = (bits & 8) != 0;
            }
        }

        private void ClearEdgeInterrupts(int startingPin, ulong value)
        {
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                if ((value & (1UL << (i * 4 + 2))) != 0)
                {
                    edgeLowState[startingPin + i] = false;
                }
                if ((value & (1UL << (i * 4 + 3))) != 0)
                {
                    edgeHighState[startingPin + i] = false;
                }
            }
        }

        // A core's GPIO IRQ is asserted while any of its INTS bits is set (level-sensitive, like the hardware line)
        private void UpdateInterrupts()
        {
            for (int c = 0; c < numberOfCores; ++c)
            {
                var asserted = false;
                for (int pin = 0; pin < NumberOfPins && !asserted; ++pin)
                {
                    asserted = PinInterruptStatus(c, pin) != 0;
                }
                IRQ[c].Set(asserted);
            }
        }

        private readonly int numberOfCores;
        private readonly DoubleWordRegisterCollection registers;
        private bool[] pullDown;
        private bool[] pullUp;
        private enum OutputOverride
        {
            Peripheral = 0,
            InversePeripheral = 1,
            Low = 2,
            High = 3
        };

        private OutputOverride[] outputOverride;
        private enum OutputEnableOverride
        {
            Peripheral = 0,
            InversePeripheral = 1,
            Disable = 2,
            Enable = 3
        };
        private OutputEnableOverride[] outputEnableOverride;
        private bool[] forcedOutputDisableMap;

        private List<Action<int, GpioFunction>> functionSelectCallbacks;

        private enum PeripheralDrive
        {
            None,
            Normal,
            Inverse
        };
        private PeripheralDrive[] peripheralDrive;
        private readonly GpioFunction[,] pinMapping;
        private const int NumberOfBank0Pins = 30;
        // FUNCSEL reset value: NULL (no function selected)
        private const int FunctionSelectNull = 0x1f;

        private struct GpioIrqEnableState
        {
            public bool EdgeHigh;
            public bool EdgeLow;
            public bool LevelHigh;
            public bool LevelLow;
        };

        private GpioIrqEnableState[,] irqProc;
        private GpioIrqEnableState[,] irqForced;

        private bool[] edgeLowState;
        private bool[] edgeHighState;
        private uint stateBitmap;
    }

}
