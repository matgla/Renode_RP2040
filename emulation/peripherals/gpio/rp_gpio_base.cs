/**
 * rp_gpio_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.GPIOPort
{

    // Common IO_BANK implementation for RP2040 and RP2350, chip specific parts
    // (function select table, register differences) are provided by derived classes.
    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public abstract class RpGpioBase : BaseGPIOPort, IRP2040Peripheral, IBlockResettable, IDoubleWordPeripheral, IGPIOReceiver, IKnownSize
    {
        protected RpGpioBase(IMachine machine, int numberOfPins, int numberOfCores, ulong address, RpGpioFunction[,] pinMapping) : base(machine, numberOfPins)
        {
            this.pinMapping = pinMapping;
            functionSelectCallbacks = new List<Action<int, RpGpioFunction>>();
            NumberOfPins = numberOfPins;
            this.numberOfCores = numberOfCores;
            registers = CreateRegisters();
            functionSelect = new int[NumberOfPins];
            ReevaluatePioActions = new List<Action<uint>>();
            pullDown = new bool[NumberOfPins];
            pullUp = new bool[NumberOfPins];
            externallyDriven = new bool[NumberOfPins];
            externalLevel = new bool[NumberOfPins];
            outputEnableOverride = new OutputEnableOverride[NumberOfPins];
            peripheralOutputEnable = new bool[NumberOfPins];
            peripheralLevel = new bool[NumberOfPins];
            peripheralLevelKnown = new bool[NumberOfPins];
            functionBitmasks = new ulong[Enum.GetValues(typeof(RpGpioFunction)).Cast<int>().Max() + 1];
            forcedOutputDisableMap = new bool[NumberOfPins];
            outputOverride = new OutputOverride[NumberOfPins];

            edgeHighState = new bool[NumberOfPins];
            edgeLowState = new bool[NumberOfPins];
            irqProc = new GpioIrqEnableState[numberOfCores, NumberOfPins];
            irqForced = new GpioIrqEnableState[numberOfCores, NumberOfPins];

            pins = Enumerable.Range(0, NumberOfPins).Select(i => (GPIO)Connections[i]).ToArray();
            OperationDone = new GPIO();
            IRQ = new GPIO[numberOfCores];
            for (int i = 0; i < numberOfCores; ++i)
            {
                IRQ[i] = new GPIO();
            }

            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));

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
                peripheralOutputEnable[i] = true;
                forcedOutputDisableMap[i] = false;
                outputOverride[i] = OutputOverride.Peripheral;
                peripheralLevel[i] = false;
                peripheralLevelKnown[i] = false;
                edgeLowState[i] = false;
                edgeHighState[i] = false;
                externallyDriven[i] = false;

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
            RebuildFunctionBitmasks();
            foreach (var callback in resetCallbacks)
            {
                callback();
            }
        }

        // IO_BANK0 or IO_QSPI alone. The pulls and OD belong to the pads, and a device keeps driving its pin. Functions are
        // told that they lost their pins. OUT and OE of SIO stay, measured on RP2350.
        public void ResetBlock()
        {
            // The pins change their levels below. With the interrupts still enabled the NVIC would keep one that the chip does
            // not raise (tests/hardware/resets_questions, Q14)
            ClearInterrupts();
            for (int i = 0; i < NumberOfPins; ++i)
            {
                WriteControl(i, FunctionSelectNull);
            }
            lock (State)
            {
                // INOVER, IRQOVER and DORMANT_WAKE are only stored
                registers.Reset();
                // The edges made by the reset
                ClearInterrupts();
            }
        }

        private void ClearInterrupts()
        {
            lock (State)
            {
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    edgeLowState[i] = false;
                    edgeHighState[i] = false;
                    for (int c = 0; c < numberOfCores; ++c)
                    {
                        irqProc[c, i] = new GpioIrqEnableState();
                        irqForced[c, i] = new GpioIrqEnableState();
                    }
                }
                UpdateInterrupts();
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

        // Effective output enable: the OEOVER field of GPIOx_CTRL selects how the
        // peripheral's own output enable (peripheralOutputEnable) applies.
        protected bool IsPinOutput(int pin)
        {
            if (forcedOutputDisableMap[pin])
            {
                return false;
            }
            switch (outputEnableOverride[pin])
            {
                case OutputEnableOverride.Peripheral:
                    return peripheralOutputEnable[pin];
                case OutputEnableOverride.InversePeripheral:
                    return !peripheralOutputEnable[pin];
                case OutputEnableOverride.Disable:
                    return false;
                default:
                    return true;
            }
        }

        // True when the output sets the level, so the pulls have no effect. The output is also enabled on pins of peripherals
        // that never drive them, their level is not known then
        private bool IsPinDriven(int pin)
        {
            return IsPinOutput(pin) && (peripheralLevelKnown[pin]
                || outputEnableOverride[pin] == OutputEnableOverride.Enable
                || outputOverride[pin] == OutputOverride.Low
                || outputOverride[pin] == OutputOverride.High);
        }

        public void SubscribeOnFunctionChange(Action<int, RpGpioFunction> callback)
        {
            functionSelectCallbacks.Add(callback);
        }

        // Reset clears the functions of all pins without calling the function
        // change callbacks.
        public void SubscribeOnReset(Action callback)
        {
            resetCallbacks.Add(callback);
        }

        public IGPIO GetGpio(int id)
        {
            return Connections[id];
        }

        // Does anything react to the edges of this pin, so that it has to see each of them? Code that only reads the level
        // from time to time doesn't count
        public bool IsPinWatched(int pin)
        {
            for (int c = 0; c < numberOfCores; ++c)
            {
                if (PinInterruptBits(irqProc[c, pin]) != 0)
                {
                    return true;
                }
            }
            return outputOverride[pin] != OutputOverride.Peripheral || outputEnableOverride[pin] != OutputEnableOverride.Peripheral
                || HasListeners(pins[pin]);
        }

        // Edges of a pin that is not watched may be left out, this keeps their trace in INTR
        public void LatchEdges(ulong rose, ulong fell)
        {
            lock (State)
            {
                for (; rose != 0; rose &= rose - 1)
                {
                    edgeHighState[System.Numerics.BitOperations.TrailingZeroCount(rose)] = true;
                }
                for (; fell != 0; fell &= fell - 1)
                {
                    edgeLowState[System.Numerics.BitOperations.TrailingZeroCount(fell)] = true;
                }
            }
        }

        // GPIO has no public way to ask about hooks. Every new one has the same empty hook, any other means that somebody listens.
        // In a Renode version with another GPIO every pin is treated as watched
        private static bool HasListeners(GPIO pin)
        {
            return emptyHook == null || !ReferenceEquals(StateChangedHook(pin), emptyHook) || Targets(pin).Count != 0;
        }

        private static Action<bool> FindEmptyHook()
        {
            try
            {
                var hook = StateChangedHook(new GPIO());
                Targets(new GPIO());
                return ReferenceEquals(hook, StateChangedHook(new GPIO())) ? hook : null;
            }
            catch (MissingFieldException)
            {
                return null;
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "stateChangedHook")]
        private static extern ref Action<bool> StateChangedHook(GPIO pin);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "targets")]
        private static extern ref IList<GPIOEndpoint> Targets(GPIO pin);

        private static readonly Action<bool> emptyHook = FindEmptyHook();

        private RpGpioFunction GetFunction(int pin)
        {
            return GetFunction(pin, functionSelect[pin]);
        }

        private RpGpioFunction GetFunction(int pin, int select)
        {
            if (pin >= pinMapping.GetLength(0) || select >= pinMapping.GetLength(1))
            {
                return RpGpioFunction.NONE;
            }

            return pinMapping[pin, select];
        }

        // Cached bitmask of pins with a given function, kept up to date on function change
        // so that a peripheral write does not check every pin.
        public ulong GetFunctionBitmask(RpGpioFunction function)
        {
            // Read without a lock by both cores and PIO, while a CTRL write changes a mask
            return Volatile.Read(ref functionBitmasks[(int)function]);
        }

        private void RebuildFunctionBitmasks()
        {
            Array.Clear(functionBitmasks, 0, functionBitmasks.Length);
            for (int i = 0; i < NumberOfPins; ++i)
            {
                AddFunctionBit(i, GetFunction(i));
            }
        }

        private void AddFunctionBit(int pin, RpGpioFunction function)
        {
            Volatile.Write(ref functionBitmasks[(int)function], functionBitmasks[(int)function] | (1UL << pin));
        }

        private void RemoveFunctionBit(int pin, RpGpioFunction function)
        {
            Volatile.Write(ref functionBitmasks[(int)function], functionBitmasks[(int)function] & ~(1UL << pin));
        }

        private void ChangeFunction(int pin, int select)
        {
            var previous = GetFunction(pin);
            RpGpioFunction function;
            lock (State)
            {
                functionSelect[pin] = select;
                function = GetFunction(pin);
                RemoveFunctionBit(pin, previous);
                AddFunctionBit(pin, function);
                // A peripheral that does not control its output enable keeps the
                // reset value; callbacks (I2C, SIO) set their own value next.
                // Without any function the output enable and the level are 0.
                peripheralOutputEnable[pin] = function != RpGpioFunction.NONE;
                peripheralLevel[pin] = false;
                peripheralLevelKnown[pin] = function == RpGpioFunction.NONE;
            }
            this.NoisyLog("GPIO{0}: has function: {1}", pin, function);
            // Without the lock: SIO takes its own lock first, then the lock of State
            foreach (var action in functionSelectCallbacks)
            {
                action(pin, function);
            }
        }

        // FUNCSEL, OUTOVER and OEOVER act together, so the pin is updated once, after all of them
        private void WriteControl(int pin, uint value)
        {
            var select = (int)(value & 0x1f);
            var newOutputOverride = (OutputOverride)((value >> OutputOverrideBit) & 0x3);
            var newOutputEnableOverride = (OutputEnableOverride)((value >> OutputEnableOverrideBit) & 0x3);

            bool changed;
            lock (State)
            {
                // A pin that was driven has to be released when the output of the new function is off
                changed = functionSelect[pin] != select && peripheralLevelKnown[pin] && IsPinOutput(pin)
                    || outputOverride[pin] != newOutputOverride
                    || outputEnableOverride[pin] != newOutputEnableOverride
                    || functionSelect[pin] != select && (newOutputOverride != OutputOverride.Peripheral
                        || newOutputEnableOverride != OutputEnableOverride.Peripheral);
                outputOverride[pin] = newOutputOverride;
                outputEnableOverride[pin] = newOutputEnableOverride;
            }

            if (functionSelect[pin] != select)
            {
                ChangeFunction(pin, select);
            }

            if (changed)
            {
                UpdatePin(pin);
            }
        }

        // Applies the output controls (OUTOVER, OEOVER, OD) to the pin after one of them changed
        private void UpdatePin(int pin)
        {
            PrepareLevelChange();
            lock (State)
            {
                if (IsPinOutput(pin))
                {
                    DrivePeripheralLevel(pin);
                }
                else
                {
                    SetPinAccordingToPulls(pin);
                }
            }
        }

        // The pin must be an output
        private void DrivePeripheralLevel(int pin)
        {
            switch (outputOverride[pin])
            {
                case OutputOverride.Low:
                    DriveLevel(pin, false);
                    return;
                case OutputOverride.High:
                    DriveLevel(pin, true);
                    return;
                default:
                    // Most peripheral models do not drive their pins at all, the pin keeps its level
                    // then. Output forced by OEOVER takes 0 as the level of such a peripheral.
                    if (peripheralLevelKnown[pin] || outputEnableOverride[pin] == OutputEnableOverride.Enable)
                    {
                        DriveLevel(pin, peripheralLevel[pin] ^ (outputOverride[pin] == OutputOverride.InversePeripheral));
                    }
                    return;
            }
        }

        private void SetPeripheralOutputEnable(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                var wasOutput = IsPinOutput(pin);
                var wasDriven = IsPinDriven(pin);
                peripheralOutputEnable[pin] = state;
                if (!wasOutput && IsPinOutput(pin))
                {
                    DrivePeripheralLevel(pin);
                }
                else if (wasDriven && !IsPinOutput(pin))
                {
                    SetPinAccordingToPulls(pin);
                }
            }
        }

        private void SetPinAccordingToPulls(int pin)
        {
            if (externallyDriven[pin])
            {
                // The output of the chip may have changed the level meanwhile
                DriveLevel(pin, externalLevel[pin]);
                return;
            }
            if (pullDown[pin] == true)
            {
                DriveLevel(pin, false);
            }
            if (pullUp[pin] == true)
            {
                DriveLevel(pin, true);
            }
        }

        // Chip specific layout of GPIOx_CTRL and interrupt registers, RP2040 by default
        protected virtual int OutputOverrideBit => 8;
        protected virtual int OutputEnableOverrideBit => 12;
        private const int InputOverrideBit = 16;
        // INTR0, followed by PROC0_INTE/F/S, PROC1_INTE/F/S and DORMANT_WAKE_INTE/F/S
        protected virtual int InterruptRegistersOffset => NumberOfPins * 8;
        // 8 pins per register
        protected virtual int NumberOfInterruptRegisters => (NumberOfPins + 7) / 8;

        // GPIOx_STATUS register
        protected virtual DoubleWordRegister CreateStatusRegister(int pinId)
        {
            return new DoubleWordRegister(this)
                .WithReservedBits(0, 8)
                .WithFlag(8, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_OUTFROMPERI")
                .WithFlag(9, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_OUTTOPAD")
                .WithReservedBits(10, 2)
                .WithFlag(12, FieldMode.Read,
                    valueProviderCallback: _ => IsPinOutput(pinId),
                    name: "GPIO" + pinId + "_STATUS_OEFROMPERI")
                .WithFlag(13, FieldMode.Read,
                    valueProviderCallback: _ => IsPinOutput(pinId),
                    name: "GPIO" + pinId + "_STATUS_OETOPAD")
                .WithReservedBits(14, 3)
                .WithFlag(17, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_INFROMPAD")
                .WithReservedBits(18, 1)
                .WithFlag(19, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_INTOPERI")
                .WithReservedBits(20, 4)
                .WithFlag(24, FieldMode.Read,
                    valueProviderCallback: _ => PinRawInterrupts(pinId) != 0,
                    name: "GPIO" + pinId + "_STATUS_IRQFROMPAD")
                .WithReservedBits(25, 1)
                .WithFlag(26, FieldMode.Read,
                    valueProviderCallback: _ => IsPinInterruptAsserted(pinId),
                    name: "GPIO" + pinId + "_STATUS_IRQTOPROC")
                .WithReservedBits(27, 5);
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

                registersMap[i * 8] = CreateStatusRegister(i);

                var control = new DoubleWordRegister(this)
                    .WithValueField(0, 5, valueProviderCallback: _ => (ulong)functionSelect[i],
                        name: "GPIO" + i + "_CTRL_FUNCSEL")
                    .WithReservedBits(5, OutputOverrideBit - 5)
                    .WithValueField(OutputOverrideBit, 2, valueProviderCallback: _ => (ulong)outputOverride[i],
                        name: "GPIO" + i + "_CTRL_OUTOVER");
                if (OutputEnableOverrideBit > OutputOverrideBit + 2)
                {
                    control.WithReservedBits(OutputOverrideBit + 2, OutputEnableOverrideBit - OutputOverrideBit - 2);
                }
                control.WithValueField(OutputEnableOverrideBit, 2, valueProviderCallback: _ => (ulong)outputEnableOverride[i],
                    name: "GPIO" + i + "_CTRL_OEOVER");
                if (OutputEnableOverrideBit + 2 < InputOverrideBit)
                {
                    control.WithReservedBits(OutputEnableOverrideBit + 2, InputOverrideBit - OutputEnableOverrideBit - 2);
                }
                control.WithValueField(InputOverrideBit, 2, name: "GPIO" + i + "_CTRL_INOVER")
                    .WithReservedBits(18, 10)
                    .WithValueField(28, 2, name: "GPIO" + i + "_CTRL_IRQOVER")
                    .WithReservedBits(30, 2)
                    .WithWriteCallback((_, value) => WriteControl(i, value));
                registersMap[i * 8 + 0x04] = control;
            }

            // Layout (RP2040 datasheet, IO_BANK0/IO_QSPI): INTR (raw, shared by both cores), then INTE/INTF/INTS for
            // PROC0, PROC1 and DORMANT_WAKE, each bank 8 pins (4 bits per pin) per register
            int numberOfIntRegisters = NumberOfInterruptRegisters;
            int bankSize = numberOfIntRegisters * 4;
            int intr = InterruptRegistersOffset;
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
        // A pin driven by its output keeps the level, the pull works after the output is turned off.
        public void SetPullDown(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                var enabled = state && !pullDown[pin];
                pullDown[pin] = state;
                if (enabled && !externallyDriven[pin] && !IsPinDriven(pin))
                {
                    DriveLevel(pin, false);
                }
            }
        }

        public void SetPullUp(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                var enabled = state && !pullUp[pin];
                pullUp[pin] = state;
                if (enabled && !externallyDriven[pin] && !IsPinDriven(pin))
                {
                    DriveLevel(pin, true);
                }
            }
        }

        public void SetPinOutput(int pin, bool state)
        {
            SetPeripheralOutputEnable(pin, state);
        }

        // Disable from PADS has greater priority than from GPIO
        public bool IsPinOutputForcedDisabled(int pin)
        {
            return forcedOutputDisableMap[pin];
        }

        public void ForcePinOutputDisable(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                // A pad register write rewrites OD every time
                if (forcedOutputDisableMap[pin] == state)
                {
                    return;
                }
                forcedOutputDisableMap[pin] = state;
                UpdatePin(pin);
            }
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

        public void SetGpioBitset(ulong bitset, RpGpioFunction peri, ulong bitmask = 0xffffffff)
        {
            PrepareLevelChange();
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

        public void SetPinDirectionBitset(ulong bitset, RpGpioFunction function, ulong bitmask = 0xffffffff)
        {
            lock (State)
            {
                ulong pins = bitmask & GetFunctionBitmask(function);
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    if ((pins & (1UL << i)) == 0) continue;
                    peripheralOutputEnable[i] = (bitset & (1UL << i)) != 0;
                }
            }
        }

        public void ClearGpioBitset(ulong bitset, RpGpioFunction peri)
        {
            PrepareLevelChange();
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

        public void ClearOutputEnableBitset(ulong bitset, RpGpioFunction peri)
        {
            PrepareLevelChange();
            lock (State)
            {
                ulong masked = bitset & GetFunctionBitmask(peri);
                while (masked != 0)
                {
                    int i = TrailingZeroCount(masked);
                    if (i >= NumberOfPins) break;
                    SetPeripheralOutputEnable(i, false);
                    masked &= masked - 1;
                }
            }
        }

        public uint GetOutputEnableBitmap()
        {
            lock (State)
            {
                uint output = 0;
                for (int i = 0; i < NumberOfPins && i < 32; ++i)
                {
                    // A pin with no function selected has no peripheral enable to report
                    if (GetFunction(i) != RpGpioFunction.NONE && IsPinOutput(i))
                    {
                        output |= 1u << i;
                    }
                }
                return output;
            }
        }

        public void SetOutputEnableBitset(ulong bitset, RpGpioFunction peri, ulong bitmask = 0xffffffff)
        {
            PrepareLevelChange();
            lock (State)
            {
                ulong masked = bitset & bitmask & GetFunctionBitmask(peri);
                while (masked != 0)
                {
                    int i = TrailingZeroCount(masked);
                    if (i >= NumberOfPins) break;
                    SetPeripheralOutputEnable(i, true);
                    masked &= masked - 1;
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
            PrepareLevelChange();
            // Called from threads of other devices, PIO and SIO change pins at the same time
            lock (State)
            {
                externallyDriven[number] = true;
                externalLevel[number] = value;
                WritePin(number, value, GetFunction(number), true);
                base.OnGPIO(number, value);
            }
        }

        // most probably may hide some bugs, but full emulation of gpio function interconnection may not be necessary in most cases
        public void WritePin(int number, bool value)
        {
            WritePin(number, value, GetFunction(number));
        }

        public void TogglePin(int number)
        {
            PrepareLevelChange();
            lock (State)
            {
                // Not State alone: with OUTOVER the pin differs from the level of the peripheral
                var level = peripheralLevelKnown[number] ? peripheralLevel[number] : State[number];
                WritePin(number, !level, GetFunction(number));
            }
        }

        // forced: the level comes from outside, it does not pass through the output controls of the pin
        public void WritePin(int number, bool value, RpGpioFunction peri, bool forced = false)
        {
            PrepareLevelChange();
            lock (State)
            {
                if (!forced)
                {
                    if (GetFunction(number) == peri)
                    {
                        peripheralLevel[number] = value;
                        peripheralLevelKnown[number] = true;
                    }
                    if (!IsPinOutput(number))
                    {
                        return;
                    }
                    switch (outputOverride[number])
                    {
                        case OutputOverride.InversePeripheral:
                            value = !value;
                            break;
                        case OutputOverride.Low:
                            value = false;
                            break;
                        case OutputOverride.High:
                            value = true;
                            break;
                    }
                }

                if (State[number] != value)
                {
                    this.NoisyLog("Setting GPIO{0} to: {1}, time: {2}, from: {3}", number, value, machine.ElapsedVirtualTime.TimeElapsed, peri);
                }
                DriveLevel(number, value);
            }
        }

        // Output of a peripheral that controls the level and the output enable together. A pin that was driven and is released
        // follows its pull, any other pin without an output is left alone, it may be driven from outside
        public void DrivePin(int pin, bool level, bool enable, RpGpioFunction function)
        {
            PrepareLevelChange();
            lock (State)
            {
                if (GetFunction(pin) != function)
                {
                    return;
                }
                var driven = peripheralLevelKnown[pin] && IsPinOutput(pin);
                peripheralLevel[pin] = level;
                peripheralLevelKnown[pin] = true;
                peripheralOutputEnable[pin] = enable;
                if (IsPinOutput(pin))
                {
                    DrivePeripheralLevel(pin);
                }
                else if (driven)
                {
                    SetPinAccordingToPulls(pin);
                }
            }
        }

        private void PrepareLevelChange()
        {
            if (LevelsChanging != null && !Monitor.IsEntered(State))
            {
                LevelsChanging();
            }
        }

        // Single path for every pin level change (drivers, pulls, overrides): updates the state, latches the edge in INTR,
        // re-evaluates the IRQ lines and propagates the level to connected receivers
        private void DriveLevel(int pin, bool value)
        {
            // stateBitmap and the interrupt lines are read-modify-write, shared by all pins
            lock (State)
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
                // A level change can only affect the IRQ lines through the interrupts enabled for this pin
                for (int c = 0; c < numberOfCores; ++c)
                {
                    if (PinInterruptBits(irqProc[c, pin]) != 0)
                    {
                        UpdateInterrupts();
                        break;
                    }
                }
                // Before the receivers, they may change the pin again
                LevelChanged?.Invoke(pin, value);
                Connections[pin].Set(value);
            }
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

        // Before levels may change, without the lock of State. A device that is simulated up to the current time only on demand has to
        // do it here: during LevelChanged another thread may wait for the pins and hold what this device needs
        public event Action LevelsChanging;

        // Every level change of any pin, cheaper than a hook on every GPIO. Called on the thread that changed the level,
        // with the lock of State
        public event Action<int, bool> LevelChanged;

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

        protected bool IsPinInterruptAsserted(int pin)
        {
            return Enumerable.Range(0, numberOfCores).Any(c => PinInterruptStatus(c, pin) != 0);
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
            // Without the lock an older result could overwrite a newer one
            lock (State)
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
        }

        private readonly GPIO[] pins;
        private readonly int numberOfCores;
        private readonly DoubleWordRegisterCollection registers;
        private bool[] pullDown;
        private bool[] pullUp;
        // pin driven by a connected device, pulls are weaker and don't change its level
        private bool[] externallyDriven;
        private bool[] externalLevel;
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
        // Output enable from the selected peripheral; the OEOVER field of GPIOx_CTRL
        // (outputEnableOverride) selects how it applies. Reset value: true.
        private bool[] peripheralOutputEnable;
        // Last level written by the selected function, before OUTOVER. It is kept also while the
        // output is off. Not known until the function writes the pin for the first time.
        private bool[] peripheralLevel;
        private bool[] peripheralLevelKnown;
        // Indexed by RpGpioFunction
        private ulong[] functionBitmasks;
        private bool[] forcedOutputDisableMap;

        private List<Action<int, RpGpioFunction>> functionSelectCallbacks;
        private readonly List<Action> resetCallbacks = new List<Action>();

        private readonly RpGpioFunction[,] pinMapping;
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
