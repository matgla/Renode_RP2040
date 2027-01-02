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
    // Converts the cycles of a device that counts them to the virtual time in nanoseconds
    public interface IPinClock
    {
        ulong TimeOf(ulong cycle);
    }

    // A device that knows the times of its output edges and drives them only when somebody is about to look at the pins.
    // The members are called without the lock of the pins, by one thread at a time
    public interface IPinEdgeSource
    {
        // Cheap check before the others, may be called from any thread
        bool HasEdges { get; }

        // Time of the first edge that is not driven yet, in nanoseconds. False when there is none up to the limit
        bool FindEdge(ulong limit, out ulong time);

        // Drives the edge that FindEdge has found, with DrivePinAt
        void DriveEdge();
    }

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
            validMask = numberOfPins >= 64 ? ulong.MaxValue : (1UL << numberOfPins) - 1;
            functionSelect = new int[NumberOfPins];
            ReevaluatePioActions = new List<Action<uint>>();
            functionBitmasks = new ulong[Enum.GetValues(typeof(RpGpioFunction)).Cast<int>().Max() + 1];
            // One extra destination: DORMANT_WAKE, after the cores
            irqProc = CreateInterruptMasks(numberOfCores + 1);
            irqForced = CreateInterruptMasks(numberOfCores + 1);
            irqAsserted = new ulong[numberOfCores];

            pins = Enumerable.Range(0, NumberOfPins).Select(i => (GPIO)Connections[i]).ToArray();
            OperationDone = new GPIO();
            IRQ = new GPIO[numberOfCores];
            for (int i = 0; i < numberOfCores; ++i)
            {
                IRQ[i] = new GPIO();
            }

            registers = CreateRegisters();
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));

            Reset();
        }

        private static ulong[][] CreateInterruptMasks(int numberOfCores)
        {
            var result = new ulong[numberOfCores][];
            for (int c = 0; c < numberOfCores; ++c)
            {
                // LEVEL_LOW, LEVEL_HIGH, EDGE_LOW and EDGE_HIGH, one mask per event.
                result[c] = new ulong[4];
            }
            return result;
        }

        public override void Reset()
        {
            base.Reset();
            lock (State)
            {
                padLevel = 0;
                inputLevel = 0;
                interruptLevel = 0;
                // Every pin has the NULL function: no output enable and a known level 0, as after a write of FUNCSEL = 0x1f
                peripheralOutput = 0;
                peripheralOutputEnable = 0;
                peripheralLevelKnown = validMask;
                externalOutput = 0;
                externalEnabled = 0;
                externalValid = 0;
                directOutput = 0;
                directDrive = 0;
                pullUpdate = 0;
                pullUpdateLevel = 0;
                pullDown = validMask;
                pullUp = 0;
                forcedOutputDisable = 0;
                outputOverrideInverse = 0;
                outputOverrideLow = 0;
                outputOverrideHigh = 0;
                outputEnableOverrideInverse = 0;
                outputEnableOverrideDisable = 0;
                outputEnableOverrideEnable = 0;
                edgeLowState = 0;
                edgeHighState = 0;
                inputEnable = 0;
                inputOverrideInverse = 0;
                inputOverrideLow = 0;
                inputOverrideHigh = 0;
                irqOverrideInverse = 0;
                irqOverrideLow = 0;
                irqOverrideHigh = 0;
                isolation = 0;
                isolatedOutputEnable = 0;
                isolatedDriven = 0;
                isolatedLevel = 0;
                isolationWarned = 0;
                writtenPullDown = validMask;
                writtenPullUp = 0;
                writtenInputEnable = 0;

                for (int c = 0; c < irqProc.Length; ++c)
                {
                    Array.Clear(irqProc[c], 0, irqProc[c].Length);
                    Array.Clear(irqForced[c], 0, irqForced[c].Length);
                }
                for (int c = 0; c < numberOfCores; ++c)
                {
                    irqAsserted[c] = 0;
                    IRQ[c].Unset();
                }
                for (int i = 0; i < NumberOfPins; ++i)
                {
                    functionSelect[i] = FunctionSelectNull;
                    State[i] = false;
                }
                RebuildFunctionBitmasks();
            }
            resetting = true;
            Interlocked.Exchange(ref observedTime, 0);
            try
            {
                foreach (var callback in resetCallbacks)
                {
                    callback();
                }
            }
            finally
            {
                lock (State)
                {
                    edgeLowState = 0;
                    edgeHighState = 0;
                    UpdateInterrupts();
                }
                resetting = false;
            }
        }

        // IO_BANK0 or IO_QSPI alone, by RESETS. The pulls, IE, OD and ISO belong to the pads, and a device keeps driving its
        // pin. Functions are told that they lost their pins. OUT and OE of SIO stay, measured on RP2350
        // (tests/hardware/resets_questions).
        public void ResetBlock()
        {
            // The pins change their levels below. With the interrupts still enabled the NVIC would keep one that the chip does
            // not raise (tests/hardware/resets_questions, Q14)
            ClearInterrupts();
            for (int i = 0; i < NumberOfPins; ++i)
            {
                // FUNCSEL = NULL with OUTOVER, OEOVER, INOVER and IRQOVER 0
                WriteDoubleWord(i * 8 + 4, FunctionSelectNull);
            }
            // The edges made by the reset
            ClearInterrupts();
        }

        private void ClearInterrupts()
        {
            lock (State)
            {
                edgeLowState = 0;
                edgeHighState = 0;
                for (int c = 0; c < irqProc.Length; ++c)
                {
                    Array.Clear(irqProc[c], 0, irqProc[c].Length);
                    Array.Clear(irqForced[c], 0, irqForced[c].Length);
                }
                UpdateInterrupts();
            }
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value)
        {
            if (IsRawInterruptRegister(offset))
            {
                // XOR and CLEAR both clear the named edge events. They do not
                // XOR or clear the level events, which follow the pin.
                lock (State)
                {
                    ClearEdgeInterrupts(GetRawInterruptStartingPin(offset), value);
                    UpdateInterrupts();
                }
                return;
            }
            if (IsControlRegister(offset))
            {
                WriteControlAlias(offset, value, ControlAlias.Xor);
                return;
            }
            lock (State)
            {
                registers.Write(offset, registers.Read(offset) ^ value);
            }
        }

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value)
        {
            if (IsRawInterruptRegister(offset))
            {
                // The SET alias of INTR clears nothing.
                return;
            }
            if (IsControlRegister(offset))
            {
                WriteControlAlias(offset, value, ControlAlias.Set);
                return;
            }
            lock (State)
            {
                registers.Write(offset, registers.Read(offset) | value);
            }
        }

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value)
        {
            if (IsRawInterruptRegister(offset))
            {
                lock (State)
                {
                    ClearEdgeInterrupts(GetRawInterruptStartingPin(offset), value);
                    UpdateInterrupts();
                }
                return;
            }
            if (IsControlRegister(offset))
            {
                WriteControlAlias(offset, value, ControlAlias.Clear);
                return;
            }
            lock (State)
            {
                registers.Write(offset, registers.Read(offset) & ~value);
            }
        }

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset)
        {
            lock (State)
            {
                return registers.Read(offset);
            }
        }

        [ConnectionRegion("SET")]
        public virtual uint ReadDoubleWordSet(long offset)
        {
            lock (State)
            {
                return registers.Read(offset);
            }
        }

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset)
        {
            lock (State)
            {
                return registers.Read(offset);
            }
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
            lock (State)
            {
                var bit = Bit(pin);
                for (int c = 0; c < numberOfCores; ++c)
                {
                    for (int type = 0; type < 4; ++type)
                    {
                        if ((irqProc[c][type] & bit) != 0)
                        {
                            return true;
                        }
                    }
                }
                // IE = 0, an override or a forced interrupt level makes the pin
                // go through Update, so its edges have to be seen (3.3)
                if (((inputOverrideInverse | inputOverrideLow | inputOverrideHigh
                    | irqOverrideInverse | irqOverrideLow | irqOverrideHigh) & bit) != 0
                    || (inputEnable & bit) == 0 || (isolation & bit) != 0)
                {
                    return true;
                }
                return (PadBypassMask() & bit) != 0 || HasListeners(pins[pin]);
            }
        }

        // Pins where the raw output of the function is not the level of the pad: OD or an output override
        private ulong PadBypassMask()
        {
            return forcedOutputDisable
                | outputOverrideInverse | outputOverrideLow | outputOverrideHigh
                | outputEnableOverrideInverse | outputEnableOverrideDisable | outputEnableOverrideEnable;
        }

        // Edges of the pins that the PIO or PWM treated as unwatched when its batch started (IsPinWatched). They keep their
        // trace in INTR. INTE may have been enabled since then, by another core: the edges are latched anyway, the pin did not go
        // through Update. Only raw edges that do not reach the pad (OD, output overrides) are left out.
        public void LatchEdges(ulong rose, ulong fell)
        {
            lock (State)
            {
                if (!resetting)
                {
                    // Only edges that reach the interrupt level: IE = 0 and a forced IRQOVER keep it, an inverse IRQOVER
                    // swaps them. A pin can rise and fall in one batch, both are latched.
                    var reach = validMask & inputEnable & ~PadBypassMask() & ~(irqOverrideLow | irqOverrideHigh);
                    var inverse = irqOverrideInverse;
                    edgeHighState |= ((rose & ~inverse) | (fell & inverse)) & reach;
                    edgeLowState |= ((fell & ~inverse) | (rose & inverse)) & reach;
                }
                UpdateInterrupts();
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
            if (pin >= pinMapping.GetLength(0) || select < 0 || select >= pinMapping.GetLength(1))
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
            Volatile.Write(ref functionBitmasks[(int)function], functionBitmasks[(int)function] | Bit(pin));
        }

        private void RemoveFunctionBit(int pin, RpGpioFunction function)
        {
            Volatile.Write(ref functionBitmasks[(int)function], functionBitmasks[(int)function] & ~Bit(pin));
        }

        // Chip specific layout of GPIOx_CTRL and interrupt registers, RP2040 by default
        protected virtual int OutputOverrideBit => 8;
        protected virtual int OutputEnableOverrideBit => 12;
        private const int InputOverrideBit = 16;
        // INTR0, followed by PROC0_INTE/F/S, PROC1_INTE/F/S and DORMANT_WAKE_INTE/F/S
        protected virtual int InterruptRegistersOffset => NumberOfPins * 8;
        // 8 pins per register
        protected virtual int NumberOfInterruptRegisters => (NumberOfPins + 7) / 8;
        protected virtual bool HasInterruptSummary => false;
        protected virtual int SummaryRegistersOffset => 0x200;

        private enum ControlAlias
        {
            Write,
            Xor,
            Set,
            Clear
        }

        private enum OutputOverride
        {
            Peripheral = 0,
            InversePeripheral = 1,
            Low = 2,
            High = 3
        }

        private enum OutputEnableOverride
        {
            Peripheral = 0,
            InversePeripheral = 1,
            Disable = 2,
            Enable = 3
        }

        private OutputOverride GetOutputOverride(int pin)
        {
            var bit = Bit(pin);
            if ((outputOverrideLow & bit) != 0) return OutputOverride.Low;
            if ((outputOverrideHigh & bit) != 0) return OutputOverride.High;
            if ((outputOverrideInverse & bit) != 0) return OutputOverride.InversePeripheral;
            return OutputOverride.Peripheral;
        }

        private OutputEnableOverride GetOutputEnableOverride(int pin)
        {
            var bit = Bit(pin);
            if ((outputEnableOverrideDisable & bit) != 0) return OutputEnableOverride.Disable;
            if ((outputEnableOverrideEnable & bit) != 0) return OutputEnableOverride.Enable;
            if ((outputEnableOverrideInverse & bit) != 0) return OutputEnableOverride.InversePeripheral;
            return OutputEnableOverride.Peripheral;
        }

        private void SetOutputOverride(int pin, OutputOverride value)
        {
            var bit = Bit(pin);
            outputOverrideInverse &= ~bit;
            outputOverrideLow &= ~bit;
            outputOverrideHigh &= ~bit;
            switch (value)
            {
                case OutputOverride.InversePeripheral: outputOverrideInverse |= bit; break;
                case OutputOverride.Low: outputOverrideLow |= bit; break;
                case OutputOverride.High: outputOverrideHigh |= bit; break;
            }
        }

        private void SetOutputEnableOverride(int pin, OutputEnableOverride value)
        {
            var bit = Bit(pin);
            outputEnableOverrideInverse &= ~bit;
            outputEnableOverrideDisable &= ~bit;
            outputEnableOverrideEnable &= ~bit;
            switch (value)
            {
                case OutputEnableOverride.InversePeripheral: outputEnableOverrideInverse |= bit; break;
                case OutputEnableOverride.Disable: outputEnableOverrideDisable |= bit; break;
                case OutputEnableOverride.Enable: outputEnableOverrideEnable |= bit; break;
            }
        }

        private uint GetOutputOverrideValue(int pin) => (uint)GetOutputOverride(pin);
        private uint GetOutputEnableOverrideValue(int pin) => (uint)GetOutputEnableOverride(pin);

        // INOVER and IRQOVER: 0 passthrough, 1 inverse, 2 force low, 3 force high
        private enum InputOverride
        {
            Peripheral = 0,
            Inverse = 1,
            Low = 2,
            High = 3
        }

        private InputOverride GetInputOverride(int pin)
        {
            var bit = Bit(pin);
            if ((inputOverrideLow & bit) != 0) return InputOverride.Low;
            if ((inputOverrideHigh & bit) != 0) return InputOverride.High;
            if ((inputOverrideInverse & bit) != 0) return InputOverride.Inverse;
            return InputOverride.Peripheral;
        }

        private InputOverride GetIrqOverride(int pin)
        {
            var bit = Bit(pin);
            if ((irqOverrideLow & bit) != 0) return InputOverride.Low;
            if ((irqOverrideHigh & bit) != 0) return InputOverride.High;
            if ((irqOverrideInverse & bit) != 0) return InputOverride.Inverse;
            return InputOverride.Peripheral;
        }

        private void SetInputOverride(int pin, InputOverride value)
        {
            var bit = Bit(pin);
            inputOverrideInverse &= ~bit;
            inputOverrideLow &= ~bit;
            inputOverrideHigh &= ~bit;
            switch (value)
            {
                case InputOverride.Inverse: inputOverrideInverse |= bit; break;
                case InputOverride.Low: inputOverrideLow |= bit; break;
                case InputOverride.High: inputOverrideHigh |= bit; break;
            }
        }

        private void SetIrqOverride(int pin, InputOverride value)
        {
            var bit = Bit(pin);
            irqOverrideInverse &= ~bit;
            irqOverrideLow &= ~bit;
            irqOverrideHigh &= ~bit;
            switch (value)
            {
                case InputOverride.Inverse: irqOverrideInverse |= bit; break;
                case InputOverride.Low: irqOverrideLow |= bit; break;
                case InputOverride.High: irqOverrideHigh |= bit; break;
            }
        }

        private uint GetInputOverrideValue(int pin) => (uint)GetInputOverride(pin);
        private uint GetIrqOverrideValue(int pin) => (uint)GetIrqOverride(pin);

        // ISO holds the output, its enable, the pulls and IE ([DS 9.7], Q11). The
        // output latch is after OUTOVER and OEOVER and before OD (path of 1.1): the
        // level and enable that reach it are latched when ISO is set. The function
        // and the overrides keep changing, STATUS shows them (Q10: OUTTOPAD and
        // OETOPAD are before ISO). Pulls and IE are held as written values, which
        // reach the pad when ISO is cleared.
        private void LatchIsolatedOutput(int pin)
        {
            bool enabled = IsPinOutput(pin, false);
            SetMaskBit(ref isolatedOutputEnable, pin, enabled);
            SetMaskBit(ref isolatedDriven, pin, enabled && IsOutputLevelKnown(pin));
            SetMaskBit(ref isolatedLevel, pin, CalculatePeripheralOutput(pin));
        }

        private void SetWrittenPullDown(int pin, bool value)
        {
            SetMaskBit(ref writtenPullDown, pin, value);
            if ((isolation & Bit(pin)) == 0)
            {
                SetMaskBit(ref pullDown, pin, value);
            }
        }

        private void SetWrittenPullUp(int pin, bool value)
        {
            SetMaskBit(ref writtenPullUp, pin, value);
            if ((isolation & Bit(pin)) == 0)
            {
                SetMaskBit(ref pullUp, pin, value);
            }
        }

        private void SetWrittenInputEnable(int pin, bool value)
        {
            SetMaskBit(ref writtenInputEnable, pin, value);
            if ((isolation & Bit(pin)) == 0)
            {
                SetMaskBit(ref inputEnable, pin, value);
            }
        }

        public void SetIsolation(int pin, bool isolated)
        {
            PrepareLevelChange();
            bool released;
            lock (State)
            {
                var bit = Bit(pin);
                bool was = (isolation & bit) != 0;
                bool driven = IsPeripheralDriven(pin);
                if (!was && isolated)
                {
                    LatchIsolatedOutput(pin);
                }
                SetMaskBit(ref isolation, pin, isolated);
                released = was && !isolated;
                if (released)
                {
                    // The function, the overrides and the written pad values take effect at once
                    isolationWarned &= ~bit;
                    pullDown = (pullDown & ~bit) | (writtenPullDown & bit);
                    pullUp = (pullUp & ~bit) | (writtenPullUp & bit);
                    inputEnable = (inputEnable & ~bit) | (writtenInputEnable & bit);
                    TakePinFromDevice(pin, driven);
                }
            }
            if (released)
            {
                Update(Bit(pin));
            }
        }

        // pad -> IE, then INOVER (input path) or IRQOVER (interrupt path)
        private bool ApplyOverride(bool pad, InputOverride value)
        {
            switch (value)
            {
                case InputOverride.Low: return false;
                case InputOverride.High: return true;
                case InputOverride.Inverse: return !pad;
                default: return pad;
            }
        }

        private bool ComputeInputLevel(int pin, bool pad)
        {
            return ApplyOverride((inputEnable & Bit(pin)) != 0 && pad, GetInputOverride(pin));
        }

        private bool ComputeInterruptLevel(int pin, bool pad)
        {
            return ApplyOverride((inputEnable & Bit(pin)) != 0 && pad, GetIrqOverride(pin));
        }

        // The level of the pad after IE, before INOVER and IRQOVER
        private bool GetPadInput(int pin) => (inputEnable & Bit(pin)) != 0 && (padLevel & Bit(pin)) != 0;

        // Effective output enable after OEOVER. OD is a pad-level override and is
        // included only when includePadDisable is true; STATUS.OETOPAD is before OD.
        private bool IsPinOutput(int pin, bool includePadDisable = true)
        {
            var bit = Bit(pin);
            if (includePadDisable && (forcedOutputDisable & bit) != 0)
            {
                return false;
            }
            switch (GetOutputEnableOverride(pin))
            {
                case OutputEnableOverride.Peripheral:
                    return (peripheralOutputEnable & bit) != 0;
                case OutputEnableOverride.InversePeripheral:
                    return (peripheralOutputEnable & bit) == 0;
                case OutputEnableOverride.Disable:
                    return false;
                default:
                    return true;
            }
        }

        protected bool IsPinOutput(int pin)
        {
            return IsPinOutput(pin, true);
        }

        protected bool IsPinOutputBeforePadDisable(int pin)
        {
            return IsPinOutput(pin, false);
        }

        private bool GetPeripheralOutputEnable(int pin)
        {
            return GetFunction(pin) != RpGpioFunction.NONE && (peripheralOutputEnable & Bit(pin)) != 0;
        }

        private bool GetPeripheralOutput(int pin)
        {
            return GetFunction(pin) != RpGpioFunction.NONE && (peripheralOutput & Bit(pin)) != 0;
        }

        protected bool GetOutputToPad(int pin)
        {
            return CalculatePeripheralOutput(pin);
        }

        private bool CalculatePeripheralOutput(int pin)
        {
            var bit = Bit(pin);
            switch (GetOutputOverride(pin))
            {
                case OutputOverride.Low:
                    return false;
                case OutputOverride.High:
                    return true;
                case OutputOverride.InversePeripheral:
                    return (peripheralOutput & bit) == 0;
                default:
                    return (peripheralOutput & bit) != 0;
            }
        }

        // Does the function (or an override) give a level, not only an output enable?
        private bool IsOutputLevelKnown(int pin)
        {
            return (peripheralLevelKnown & Bit(pin)) != 0
                || GetOutputEnableOverride(pin) == OutputEnableOverride.Enable
                || GetOutputOverride(pin) == OutputOverride.Low
                || GetOutputOverride(pin) == OutputOverride.High;
        }

        // Output enable at the pad: after OEOVER, the ISO latch and OD
        private bool IsOutputAtPad(int pin)
        {
            var bit = Bit(pin);
            if ((forcedOutputDisable & bit) != 0)
            {
                return false;
            }
            return (isolation & bit) != 0 ? (isolatedOutputEnable & bit) != 0 : IsPinOutput(pin, false);
        }

        private bool IsPeripheralDriven(int pin)
        {
            if (!IsOutputAtPad(pin))
            {
                return false;
            }
            var bit = Bit(pin);
            return (isolation & bit) != 0 ? (isolatedDriven & bit) != 0 : IsOutputLevelKnown(pin);
        }

        // An output that starts to drive the pad, here with OD = 0 or ISO = 0, releases the level of a device, as a write of
        // CTRL or of the output enable does
        private void TakePinFromDevice(int pin, bool drivenBefore)
        {
            if (!drivenBefore && IsPeripheralDriven(pin))
            {
                externalEnabled &= ~Bit(pin);
            }
        }

        private bool GetOutputLevelAtPad(int pin)
        {
            var bit = Bit(pin);
            return (isolation & bit) != 0 ? (isolatedLevel & bit) != 0 : CalculatePeripheralOutput(pin);
        }

        // One warning per pin and isolation: the function drives another level than the latched one
        private void WarnIfIsolatedOutputDiffers(int pin)
        {
            var bit = Bit(pin);
            if ((isolationWarned & bit) != 0 || GetFunction(pin) == RpGpioFunction.NONE
                || !IsPinOutput(pin, true) || !IsOutputLevelKnown(pin))
            {
                return;
            }
            var level = CalculatePeripheralOutput(pin);
            if ((isolatedDriven & bit) != 0 && ((isolatedLevel & bit) != 0) == level)
            {
                return;
            }
            isolationWarned |= bit;
            this.Log(LogLevel.Warning, "GPIO{0}: {1} drives {2}, but the pad is isolated (ISO = 1) and keeps its latched output until ISO is cleared",
                pin, GetFunction(pin), level ? 1 : 0);
        }

        private bool CalculatePadLevel(int pin)
        {
            var bit = Bit(pin);
            if ((directDrive & bit) != 0)
            {
                return (directOutput & bit) != 0;
            }
            if ((externalEnabled & bit) != 0)
            {
                return (externalOutput & bit) != 0;
            }
            if (IsPeripheralDriven(pin))
            {
                return GetOutputLevelAtPad(pin);
            }
            if ((boardPull & bit) != 0)
            {
                // A pull of the board (BOOTSEL on SS) is stronger than the pulls of the pad and weaker than an output
                return (boardPullLevel & bit) != 0;
            }
            if ((pullUpdate & bit) != 0)
            {
                return (pullUpdateLevel & bit) != 0;
            }
            if (IsOutputAtPad(pin))
            {
                // An enabled output of a peripheral that has not written a
                // level yet keeps the previous pad level. A pull-specific
                // update above is the exception: it applies the new pull.
                return (padLevel & bit) != 0;
            }
            if ((externalValid & bit) != 0)
            {
                // A peripheral write may override an external level while its
                // output is enabled. Keep that level as the fallback when the
                // output is later released.
                return (externalOutput & bit) != 0;
            }
            bool up = (pullUp & bit) != 0;
            bool down = (pullDown & bit) != 0;
            if (up != down)
            {
                return up;
            }
            // No pulls, or bus keeper mode: retain the last level.
            return (padLevel & bit) != 0;
        }

        // FUNCSEL, OUTOVER and OEOVER act together, so the pin is updated once, after all of them
        private void WriteControl(int pin, uint value)
        {
            var select = (int)(value & 0x1f);
            var newOutputOverride = (OutputOverride)((value >> OutputOverrideBit) & 0x3);
            var newOutputEnableOverride = (OutputEnableOverride)((value >> OutputEnableOverrideBit) & 0x3);
            var newInputOverride = (InputOverride)((value >> InputOverrideBit) & 0x3);
            var newIrqOverride = (InputOverride)((value >> 28) & 0x3);
            // WriteControlAlias calls this method with State already held. It
            // finishes the callbacks and Update after releasing the lock.
            bool deferCallbacks = Monitor.IsEntered(State);
            PrepareLevelChange();
            RpGpioFunction function;
            bool functionChanged;
            lock (State)
            {
                var previousFunction = GetFunction(pin);
                functionChanged = functionSelect[pin] != select;
                SetOutputOverride(pin, newOutputOverride);
                SetOutputEnableOverride(pin, newOutputEnableOverride);
                SetInputOverride(pin, newInputOverride);
                SetIrqOverride(pin, newIrqOverride);
                if (functionChanged)
                {
                    functionSelect[pin] = select;
                    function = GetFunction(pin);
                    RemoveFunctionBit(pin, previousFunction);
                    AddFunctionBit(pin, function);
                    // A peripheral that does not control its output enable keeps the
                    // reset value; callbacks (I2C, SIO) set their own value next.
                    // Without any function the output enable and the level are 0.
                    if (function == RpGpioFunction.NONE)
                    {
                        SetMaskBit(ref peripheralOutputEnable, pin, false);
                        peripheralLevelKnown |= Bit(pin);
                    }
                    else
                    {
                        SetMaskBit(ref peripheralOutputEnable, pin, true);
                        peripheralLevelKnown &= ~Bit(pin);
                    }
                    SetMaskBit(ref peripheralOutput, pin, false);
                }
                else
                {
                    function = GetFunction(pin);
                }
                if (IsPeripheralDriven(pin))
                {
                    externalEnabled &= ~Bit(pin);
                }
            }
            this.NoisyLog("GPIO{0}: has function: {1}", pin, function);
            // Without the lock: SIO takes its own lock first, then the lock of State
            if (functionChanged && !deferCallbacks)
            {
                foreach (var action in functionSelectCallbacks)
                {
                    action(pin, function);
                }
            }
            if (!deferCallbacks)
            {
                Update(Bit(pin));
            }
        }

        private void WriteControlAlias(long offset, uint value, ControlAlias alias)
        {
            int pin = (int)((offset - 4) / 8);
            PrepareLevelChange();
            bool functionChanged;
            RpGpioFunction function;
            lock (State)
            {
                uint current = registers.Read(offset);
                uint result;
                switch (alias)
                {
                    case ControlAlias.Xor: result = current ^ value; break;
                    case ControlAlias.Set: result = current | value; break;
                    case ControlAlias.Clear: result = current & ~value; break;
                    default: result = value; break;
                }
                int previousSelect = functionSelect[pin];
                // WriteControl sees that State is held and defers its callbacks
                // and Update to this method. Plain writes come here as well.
                registers.Write(offset, result);
                functionChanged = previousSelect != functionSelect[pin];
                function = GetFunction(pin);
            }
            if (functionChanged)
            {
                foreach (var action in functionSelectCallbacks)
                {
                    action(pin, function);
                }
            }
            Update(Bit(pin));
        }

        // GPIOx_STATUS register
        protected virtual DoubleWordRegister CreateStatusRegister(int pinId)
        {
            return new DoubleWordRegister(this)
                .WithReservedBits(0, 8)
                .WithFlag(8, FieldMode.Read,
                    valueProviderCallback: _ => GetPeripheralOutput(pinId),
                    name: "GPIO" + pinId + "_STATUS_OUTFROMPERI")
                .WithFlag(9, FieldMode.Read,
                    valueProviderCallback: _ => GetOutputToPad(pinId),
                    name: "GPIO" + pinId + "_STATUS_OUTTOPAD")
                .WithReservedBits(10, 2)
                .WithFlag(12, FieldMode.Read,
                    valueProviderCallback: _ => GetPeripheralOutputEnable(pinId),
                    name: "GPIO" + pinId + "_STATUS_OEFROMPERI")
                .WithFlag(13, FieldMode.Read,
                    valueProviderCallback: _ => IsPinOutputBeforePadDisable(pinId),
                    name: "GPIO" + pinId + "_STATUS_OETOPAD")
                .WithReservedBits(14, 3)
                .WithFlag(17, FieldMode.Read,
                    valueProviderCallback: _ => GetInputFromPad(pinId),
                    name: "GPIO" + pinId + "_STATUS_INFROMPAD")
                .WithReservedBits(18, 1)
                .WithFlag(19, FieldMode.Read,
                    valueProviderCallback: _ => GetInputToPeripheral(pinId),
                    name: "GPIO" + pinId + "_STATUS_INTOPERI")
                .WithReservedBits(20, 4)
                .WithFlag(24, FieldMode.Read,
                    valueProviderCallback: _ => GetInterruptFromPad(pinId),
                    name: "GPIO" + pinId + "_STATUS_IRQFROMPAD")
                .WithReservedBits(25, 1)
                .WithFlag(26, FieldMode.Read,
                    valueProviderCallback: _ => IsPinInterruptAsserted(pinId),
                    name: "GPIO" + pinId + "_STATUS_IRQTOPROC")
                .WithReservedBits(27, 5);
        }

        protected bool GetInputFromPad(int pin) => GetPadInput(pin);
        private bool GetInputToPeripheral(int pin) => (inputLevel & Bit(pin)) != 0;
        private bool GetInterruptFromPad(int pin) => GetPadInput(pin);
        protected bool IsPinInterruptAsserted(int pin) => (interruptLevel & Bit(pin)) != 0;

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
                    .WithValueField(OutputOverrideBit, 2, valueProviderCallback: _ => GetOutputOverrideValue(i),
                        name: "GPIO" + i + "_CTRL_OUTOVER");
                if (OutputEnableOverrideBit > OutputOverrideBit + 2)
                {
                    control.WithReservedBits(OutputOverrideBit + 2, OutputEnableOverrideBit - OutputOverrideBit - 2);
                }
                control.WithValueField(OutputEnableOverrideBit, 2, valueProviderCallback: _ => GetOutputEnableOverrideValue(i),
                    name: "GPIO" + i + "_CTRL_OEOVER");
                if (OutputEnableOverrideBit + 2 < InputOverrideBit)
                {
                    control.WithReservedBits(OutputEnableOverrideBit + 2, InputOverrideBit - OutputEnableOverrideBit - 2);
                }
                control.WithValueField(InputOverrideBit, 2, valueProviderCallback: _ => GetInputOverrideValue(i),
                        name: "GPIO" + i + "_CTRL_INOVER")
                    .WithReservedBits(18, 10)
                    .WithValueField(28, 2, valueProviderCallback: _ => GetIrqOverrideValue(i),
                        name: "GPIO" + i + "_CTRL_IRQOVER")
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
                            lock (State)
                            {
                                // Edge events are write-1-to-clear, level events follow the pin and cannot be cleared
                                ClearEdgeInterrupts(startingPin, value);
                                UpdateInterrupts();
                            }
                        }, name: "INTR" + p);
            }

            // PROC0, PROC1 and DORMANT_WAKE share the layout; the last one has no IRQ line
            for (int dest = 0; dest <= numberOfCores; ++dest)
            {
                int c = dest;
                string prefix = dest < numberOfCores ? "PROC" + c : "DORMANT_WAKE";
                int inte = intr + bankSize + c * 3 * bankSize;
                for (int p = 0; p < numberOfIntRegisters; ++p)
                {
                    int startingPin = p * 8;
                    registersMap[inte + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, valueProviderCallback: _ => GetInterruptBits(irqProc, c, startingPin),
                            writeCallback: (_, value) =>
                            {
                                lock (State)
                                {
                                    SetInterruptBits(irqProc, c, startingPin, value);
                                    UpdateInterrupts();
                                }
                            }, name: prefix + "_INTE" + p);
                    registersMap[inte + bankSize + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, valueProviderCallback: _ => GetInterruptBits(irqForced, c, startingPin),
                            writeCallback: (_, value) =>
                            {
                                lock (State)
                                {
                                    SetInterruptBits(irqForced, c, startingPin, value);
                                    UpdateInterrupts();
                                }
                            }, name: prefix + "_INTF" + p);
                    registersMap[inte + 2 * bankSize + p * 4] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => BuildInterruptStatus(c, startingPin),
                            name: prefix + "_INTS" + p);
                }
            }

            CreateSummaryRegisters(registersMap);

            return new DoubleWordRegisterCollection(this, registersMap);
        }

        // RP2350 IO_BANK0: IRQSUMMARY at 0x200, one bit per pin, secure halves
        // only; the non-secure halves read 0 (ACCESSCTRL is not modelled, M3).
        protected virtual void CreateSummaryRegisters(Dictionary<long, DoubleWordRegister> registersMap)
        {
            if (!HasInterruptSummary)
            {
                return;
            }
            for (int dest = 0; dest <= numberOfCores; ++dest)
            {
                int c = dest;
                for (int half = 0; half < 4; ++half)
                {
                    int pinBase = (half & 1) != 0 ? 32 : 0;
                    bool secure = (half & 2) == 0;
                    // SECURE0, SECURE1 (GPIO32-47), NONSECURE0, NONSECURE1 [SDK io_bank0.h]
                    int offset = SummaryRegistersOffset + c * 16 + (half >> 1) * 8 + (half & 1) * 4;
                    registersMap[offset] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, FieldMode.Read,
                            valueProviderCallback: _ => secure ? BuildSummary(c, pinBase) : 0,
                            name: "IRQSUMMARY_" + c + "_" + half);
                }
            }
        }

        // The pad register reads what was written, also while ISO holds it
        public bool GetPullDown(int pin)
        {
            lock (State)
            {
                return (writtenPullDown & Bit(pin)) != 0;
            }
        }

        public bool GetPullUp(int pin)
        {
            lock (State)
            {
                return (writtenPullUp & Bit(pin)) != 0;
            }
        }

        // Pull writes are allowed to replace the level even when an enabled
        // peripheral output is still unknown. Other updates retain that level.
        private void SetPullUpdate(int pin)
        {
            var bit = Bit(pin);
            pullUpdate &= ~bit;
            pullUpdateLevel &= ~bit;
            if ((externalValid & bit) != 0 || IsPeripheralDriven(pin))
            {
                return;
            }
            bool up = (pullUp & bit) != 0;
            bool down = (pullDown & bit) != 0;
            if (up != down)
            {
                pullUpdate |= bit;
                if (up)
                {
                    pullUpdateLevel |= bit;
                }
            }
        }

        // A pad write changes both pulls and OD together. In particular, enabling
        // both pulls is bus keeper mode and must not produce two intermediate edges.
        public void SetPadControls(int pin, bool down, bool up, bool outputDisabled, bool inputEnabled, bool applyPulls = false)
        {
            PrepareLevelChange();
            lock (State)
            {
                var bit = Bit(pin);
                bool isolated = (isolation & bit) != 0;
                bool driven = IsPeripheralDriven(pin);
                bool pullsChanged = ((writtenPullDown & bit) != 0) != down
                    || ((writtenPullUp & bit) != 0) != up;
                bool outputDisableChanged = ((forcedOutputDisable & bit) != 0) != outputDisabled;
                SetWrittenPullDown(pin, down);
                SetWrittenPullUp(pin, up);
                SetMaskBit(ref forcedOutputDisable, pin, outputDisabled);
                SetWrittenInputEnable(pin, inputEnabled);
                TakePinFromDevice(pin, driven);
                // An IE-only write recomputes the input and interrupt levels
                // through Update, but must not apply the pulls again. While ISO
                // holds the pulls, they wait for ISO = 0.
                if (!isolated && (applyPulls || pullsChanged || outputDisabled && outputDisableChanged))
                {
                    SetPullUpdate(pin);
                }
            }
            Update(Bit(pin));
        }

        public void SetPullDown(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                var bit = Bit(pin);
                bool changed = ((writtenPullDown & bit) != 0) != state;
                SetWrittenPullDown(pin, state);
                if (changed && (isolation & bit) == 0)
                {
                    SetPullUpdate(pin);
                }
            }
            Update(Bit(pin));
        }

        public void SetPullUp(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                var bit = Bit(pin);
                bool changed = ((writtenPullUp & bit) != 0) != state;
                SetWrittenPullUp(pin, state);
                if (changed && (isolation & bit) == 0)
                {
                    SetPullUpdate(pin);
                }
            }
            Update(Bit(pin));
        }

        public void SetPinOutput(int pin, bool state)
        {
            SetPeripheralOutputEnable(pin, state);
        }

        private void SetPeripheralOutputEnable(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                SetMaskBit(ref peripheralOutputEnable, pin, state);
                if (IsPeripheralDriven(pin))
                {
                    externalEnabled &= ~Bit(pin);
                }
            }
            Update(Bit(pin));
        }

        // Disable from PADS has greater priority than from GPIO
        public bool IsPinOutputForcedDisabled(int pin)
        {
            lock (State)
            {
                return (forcedOutputDisable & Bit(pin)) != 0;
            }
        }

        public void ForcePinOutputDisable(int pin, bool state)
        {
            PrepareLevelChange();
            lock (State)
            {
                SetMaskBit(ref forcedOutputDisable, pin, state);
                if (IsPeripheralDriven(pin))
                {
                    externalEnabled &= ~Bit(pin);
                }
            }
            Update(Bit(pin));
        }

        public bool GetGpioState(uint number)
        {
            lock (State)
            {
                return (padLevel & Bit((int)number)) != 0;
            }
        }

        public uint GetGpioStateBitmap()
        {
            lock (State)
            {
                // The level functions see: after IE and INOVER, not the pad
                return (uint)inputLevel;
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
            PrepareLevelChange();
            lock (State)
            {
                ulong masked = bitmask & GetFunctionBitmask(function) & validMask;
                for (; masked != 0; masked &= masked - 1)
                {
                    int i = TrailingZeroCount(masked);
                    SetPeripheralOutputEnable(i, (bitset & Bit(i)) != 0);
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
            lock (State)
            {
                return registers.Read(offset);
            }
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            if (IsControlRegister(offset))
            {
                // Under the lock of State, as the aliases. Function callbacks run without it.
                WriteControlAlias(offset, value, ControlAlias.Write);
                return;
            }
            lock (State)
            {
                registers.Write(offset, value);
            }
        }

        public override void OnGPIO(int number, bool value)
        {
            PrepareLevelChange();
            lock (State)
            {
                SetMaskBit(ref externalEnabled, number, true);
                SetMaskBit(ref externalValid, number, true);
                SetMaskBit(ref externalOutput, number, value);
                Update(Bit(number));
                base.OnGPIO(number, value);
            }
        }

        // Release the level supplied by a connected device. The selected peripheral
        // still drives the pin if it is enabled; otherwise its pulls take over.
        public void ReleasePin(int number)
        {
            PrepareLevelChange();
            lock (State)
            {
                externalEnabled &= ~Bit(number);
                externalValid &= ~Bit(number);
                externalOutput &= ~Bit(number);
                SetPullUpdate(number);
            }
            Update(Bit(number));
        }

        // A pull of the board outside the chip, such as the BOOTSEL button on SS: stronger than the pulls of the pad,
        // weaker than an output. It is not changed by a reset of the chip.
        public void SetBoardPull(int number, bool enabled, bool level = false)
        {
            PrepareLevelChange();
            lock (State)
            {
                SetMaskBit(ref boardPull, number, enabled);
                SetMaskBit(ref boardPullLevel, number, level);
            }
            Update(Bit(number));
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
                var bit = Bit(number);
                var level = (peripheralLevelKnown & bit) != 0 ? (peripheralOutput & bit) != 0 : (padLevel & bit) != 0;
                WritePin(number, !level, GetFunction(number));
            }
        }

        // forced: the level comes from outside, it does not pass through the output controls of the pin
        public void WritePin(int number, bool value, RpGpioFunction peri, bool forced = false)
        {
            PrepareLevelChange();
            lock (State)
            {
                var bit = Bit(number);
                if (forced)
                {
                    SetMaskBit(ref externalEnabled, number, true);
                    SetMaskBit(ref externalValid, number, true);
                    SetMaskBit(ref externalOutput, number, value);
                    Update(bit);
                    base.OnGPIO(number, value);
                    return;
                }

                bool functionMatches = GetFunction(number) == peri;
                if (functionMatches)
                {
                    SetMaskBit(ref peripheralOutput, number, value);
                    peripheralLevelKnown |= bit;
                }
                if (!IsOutputAtPad(number))
                {
                    // The peripheral level is stored even while its output is off,
                    // but the pad is not driven by this write.
                    return;
                }
                if (!functionMatches && (isolation & bit) == 0)
                {
                    // Preserve the old public WritePin behavior for a caller that
                    // names a different function: drive this value once, with the
                    // output overrides applied.
                    switch (GetOutputOverride(number))
                    {
                        case OutputOverride.InversePeripheral: value = !value; break;
                        case OutputOverride.Low: value = false; break;
                        case OutputOverride.High: value = true; break;
                    }
                    directDrive |= bit;
                    SetMaskBit(ref directOutput, number, value);
                }
                else if (IsPeripheralDriven(number))
                {
                    externalEnabled &= ~bit;
                }
                if (((padLevel & bit) != 0) != value)
                {
                    this.NoisyLog("Setting GPIO{0} to: {1}, time: {2}, from: {3}", number, value, machine.ElapsedVirtualTime.TimeElapsed, peri);
                }
                Update(bit);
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
                var bit = Bit(pin);
                SetMaskBit(ref peripheralOutput, pin, level);
                peripheralLevelKnown |= bit;
                SetMaskBit(ref peripheralOutputEnable, pin, enable);
                if (IsPeripheralDriven(pin))
                {
                    externalEnabled &= ~bit;
                }
                Update(bit);
            }
        }

        // The same for an edge that belongs to an earlier moment of the virtual time, in nanoseconds
        public void DrivePinAt(ulong time, int pin, bool level, bool enable, RpGpioFunction function)
        {
            var outer = BeginChange(null, time);
            try
            {
                DrivePin(pin, level, enable, function);
            }
            finally
            {
                EndChange(outer);
            }
        }

        // Levels changed by this thread until EndChange belong to this time, a cycle of the clock or nanoseconds without one
        public static PinChange BeginChange(IPinClock clock, ulong value)
        {
            var outer = currentChange;
            currentChange = new PinChange { Known = true, Clock = clock, Value = value };
            return outer;
        }

        public static void EndChange(PinChange outer)
        {
            currentChange = outer;
        }

        // Time of the change in progress, null when it happens now
        public static ulong? ChangeTime => !currentChange.Known ? null
            : currentChange.Clock?.TimeOf(currentChange.Value) ?? currentChange.Value;

        public struct PinChange
        {
            public bool Known;
            public IPinClock Clock;
            public ulong Value;
        }

        public void AddEdgeSource(IPinEdgeSource source)
        {
            edgeSources.Add(source);
        }

        // Drives the edges of all sources up to the given time, in the order of their times. Never waits: returns false when
        // another thread is doing it, the caller must not go on to this time then
        public bool DriveEdges(ulong time)
        {
            if (!edgeSources.Exists(source => source.HasEdges))
            {
                MarkObserved(time);
                return true;
            }
            if (!Monitor.TryEnter(edgeLock))
            {
                return false;
            }
            try
            {
                if (drivingEdges)
                {
                    return true;
                }
                drivingEdges = true;
                try
                {
                    while (true)
                    {
                        IPinEdgeSource first = null;
                        var firstTime = ulong.MaxValue;
                        foreach (var source in edgeSources)
                        {
                            if (source.HasEdges && source.FindEdge(time, out var edge) && (first == null || edge < firstTime))
                            {
                                first = source;
                                firstTime = edge;
                            }
                        }
                        if (first == null)
                        {
                            MarkObserved(time);
                            return true;
                        }
                        first.DriveEdge();
                    }
                }
                finally
                {
                    drivingEdges = false;
                }
            }
            finally
            {
                Monitor.Exit(edgeLock);
            }
        }

        // Devices have already seen the pins up to this time. A core may be ahead of the other one within a quantum, so an
        // output that the other core starts now has to begin here, its edges would be lost in the past
        public ulong ObservedTime => Interlocked.Read(ref observedTime);

        private void MarkObserved(ulong time)
        {
            var before = Interlocked.Read(ref observedTime);
            while (time > before)
            {
                var seen = Interlocked.CompareExchange(ref observedTime, time, before);
                if (seen == before)
                {
                    return;
                }
                before = seen;
            }
        }

        // Brings every device that drives pins from behind to the given time. Returns false when one of them is not there yet,
        // because it is being executed right now, maybe by the caller
        public bool SimulatePins(ulong time)
        {
            if (Monitor.IsEntered(edgeLock) || Monitor.IsEntered(State) || !DriveEdges(time))
            {
                return false;
            }
            var reached = true;
            foreach (var simulator in PinSimulators)
            {
                reached &= simulator(time);
            }
            return reached;
        }

        // Called by SimulatePins, they return true when they have reached the time
        public List<Func<ulong, bool>> PinSimulators { get; } = new List<Func<ulong, bool>>();

        // Masks of pins read by devices that have to see every edge, used by IsPinRead
        public List<Func<ulong>> PinReaders { get; } = new List<Func<ulong>>();

        public bool IsPinRead(int pin)
        {
            return PinReaders.Exists(reader => (reader() >> pin & 1) != 0);
        }

        private void PrepareLevelChange()
        {
            if (LevelsChanging != null && !Monitor.IsEntered(State))
            {
                LevelsChanging();
            }
        }

        // Single path for every pin level change (drivers, pulls, overrides): updates
        // the pad and input levels, latches edges, re-evaluates IRQ lines and then
        // propagates the levels to connected receivers.
        private void Update(ulong mask)
        {
            if (mask == 0)
            {
                return;
            }
            lock (State)
            {
                mask &= validMask;
                var oldPadLevel = padLevel;
                var oldInputLevel = inputLevel;
                var oldInterruptLevel = interruptLevel;
                var newPadLevel = padLevel;
                var newInputLevel = inputLevel;
                var newInterruptLevel = interruptLevel;
                for (ulong remaining = mask; remaining != 0; remaining &= remaining - 1)
                {
                    int pin = TrailingZeroCount(remaining);
                    var bit = Bit(pin);
                    if ((isolation & bit) != 0)
                    {
                        WarnIfIsolatedOutputDiffers(pin);
                    }
                    bool pad = CalculatePadLevel(pin);
                    if (pad)
                    {
                        newPadLevel |= bit;
                    }
                    else
                    {
                        newPadLevel &= ~bit;
                    }
                    if (ComputeInputLevel(pin, pad))
                    {
                        newInputLevel |= bit;
                    }
                    else
                    {
                        newInputLevel &= ~bit;
                    }
                    if (ComputeInterruptLevel(pin, pad))
                    {
                        newInterruptLevel |= bit;
                    }
                    else
                    {
                        newInterruptLevel &= ~bit;
                    }
                }
                padLevel = newPadLevel;
                inputLevel = newInputLevel;
                interruptLevel = newInterruptLevel;

                var padChanged = oldPadLevel ^ newPadLevel;
                var inputChanged = oldInputLevel ^ newInputLevel;
                var interruptChanged = oldInterruptLevel ^ newInterruptLevel;
                for (ulong remaining = padChanged; remaining != 0; remaining &= remaining - 1)
                {
                    int pin = TrailingZeroCount(remaining);
                    State[pin] = (newPadLevel & Bit(pin)) != 0;
                }
                // Edges follow the interrupt level (IE and IRQOVER, no INOVER);
                // a change of IE or IRQOVER latches one, a change of INOVER none
                if (!resetting)
                {
                    edgeHighState |= interruptChanged & newInterruptLevel;
                    edgeLowState |= interruptChanged & ~newInterruptLevel;
                }
                directDrive &= ~mask;
                directOutput &= ~mask;
                pullUpdate &= ~mask;
                pullUpdateLevel &= ~mask;
                UpdateInterrupts();

                // Before the receivers, they may change the pin again.
                var changed = padChanged | inputChanged;
                for (ulong remaining = changed; remaining != 0; remaining &= remaining - 1)
                {
                    int pin = TrailingZeroCount(remaining);
                    bool level = (inputLevel & Bit(pin)) != 0;
                    if ((inputChanged & Bit(pin)) != 0)
                    {
                        LevelChanged?.Invoke(pin, level);
                    }
                    if ((padChanged & Bit(pin)) != 0)
                    {
                        Connections[pin].Set((padLevel & Bit(pin)) != 0);
                    }
                }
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

        private static ulong Bit(int pin) => 1UL << pin;

        private static void SetMaskBit(ref ulong mask, int pin, bool value)
        {
            if (value)
            {
                mask |= 1UL << pin;
            }
            else
            {
                mask &= ~(1UL << pin);
            }
        }

        private static int TrailingZeroCount(ulong value)
        {
            if (value == 0) return 64;
            return System.Numerics.BitOperations.TrailingZeroCount(value);
        }

        private bool IsControlRegister(long offset)
        {
            return offset >= 4 && offset < NumberOfPins * 8 && (offset & 7) == 4;
        }

        private bool IsRawInterruptRegister(long offset)
        {
            int intr = InterruptRegistersOffset;
            for (int p = 0; p < NumberOfInterruptRegisters; ++p)
            {
                if (offset == intr + p * 4)
                {
                    return true;
                }
            }
            return false;
        }

        private int GetRawInterruptStartingPin(long offset)
        {
            return (int)((offset - InterruptRegistersOffset) / 4) * 8;
        }

        // 4 bits per pin: LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH
        private uint PinRawInterrupts(int pin)
        {
            uint ret = 0;
            bool level = (interruptLevel & Bit(pin)) != 0;
            ret |= !level ? 1u << 0 : 0;
            ret |= level ? 1u << 1 : 0;
            ret |= (edgeLowState & Bit(pin)) != 0 ? 1u << 2 : 0;
            ret |= (edgeHighState & Bit(pin)) != 0 ? 1u << 3 : 0;
            return ret;
        }

        private uint PinInterruptStatus(int core, int pin)
        {
            uint ret = 0;
            bool level = (interruptLevel & Bit(pin)) != 0;
            var bit = Bit(pin);
            if (!level && (irqProc[core][0] & bit) != 0) ret |= 1u << 0;
            if (level && (irqProc[core][1] & bit) != 0) ret |= 1u << 1;
            if ((edgeLowState & bit) != 0 && (irqProc[core][2] & bit) != 0) ret |= 1u << 2;
            if ((edgeHighState & bit) != 0 && (irqProc[core][3] & bit) != 0) ret |= 1u << 3;
            for (int type = 0; type < 4; ++type)
            {
                if ((irqForced[core][type] & bit) != 0) ret |= 1u << type;
            }
            return ret;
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

        protected uint BuildSummary(int dest, int pinBase)
        {
            uint ret = 0;
            for (int i = 0; i < 32; ++i)
            {
                int pin = pinBase + i;
                if (pin < NumberOfPins && PinInterruptStatus(dest, pin) != 0)
                {
                    ret |= 1u << i;
                }
            }
            return ret;
        }

        private uint GetInterruptBits(ulong[][] states, int core, int startingPin)
        {
            uint ret = 0;
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                int pin = startingPin + i;
                for (int type = 0; type < 4; ++type)
                {
                    if ((states[core][type] & Bit(pin)) != 0) ret |= 1u << (i * 4 + type);
                }
            }
            return ret;
        }

        private void SetInterruptBits(ulong[][] states, int core, int startingPin, ulong value)
        {
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                int pin = startingPin + i;
                for (int type = 0; type < 4; ++type)
                {
                    if ((value & (1UL << (i * 4 + type))) != 0)
                    {
                        states[core][type] |= Bit(pin);
                    }
                    else
                    {
                        states[core][type] &= ~Bit(pin);
                    }
                }
            }
        }

        private void ClearEdgeInterrupts(int startingPin, ulong value)
        {
            for (int i = 0; i < 8 && startingPin + i < NumberOfPins; ++i)
            {
                int pin = startingPin + i;
                if ((value & (1UL << (i * 4 + 2))) != 0)
                {
                    edgeLowState &= ~Bit(pin);
                }
                if ((value & (1UL << (i * 4 + 3))) != 0)
                {
                    edgeHighState &= ~Bit(pin);
                }
            }
        }

        // A core's GPIO IRQ is asserted while any of its INTS bits is set (level-sensitive, like the hardware line)
        private void UpdateInterrupts()
        {
            lock (State)
            {
                for (int c = 0; c < numberOfCores; ++c)
                {
                    var asserted = ((~interruptLevel & validMask) & irqProc[c][0])
                        | (interruptLevel & irqProc[c][1])
                        | (edgeLowState & irqProc[c][2])
                        | (edgeHighState & irqProc[c][3])
                        | irqForced[c][0] | irqForced[c][1] | irqForced[c][2] | irqForced[c][3];
                    asserted &= validMask;
                    if (asserted != irqAsserted[c])
                    {
                        irqAsserted[c] = asserted;
                        IRQ[c].Set(asserted != 0);
                    }
                }
            }
        }

        private readonly GPIO[] pins;
        protected readonly int numberOfCores;
        private readonly DoubleWordRegisterCollection registers;
        private readonly ulong validMask;

        // Output and output enable from the selected function, before OUTOVER/OEOVER.
        private ulong peripheralOutput;
        private ulong peripheralOutputEnable;
        private ulong peripheralLevelKnown;
        // A connected device can drive a pin through OnGPIO. A later peripheral
        // write that actually drives the pin releases this external level.
        private ulong externalOutput;
        private ulong externalEnabled;
        private ulong externalValid;
        // A one-write level for the legacy WritePin call with another function.
        private ulong directOutput;
        private ulong directDrive;
        // A pull write is the one update that may replace an unknown output level.
        private ulong pullUpdate;
        private ulong pullUpdateLevel;
        // Reset pad callbacks establish levels without creating interrupt edges.
        private bool resetting;
        private readonly List<IPinEdgeSource> edgeSources = new List<IPinEdgeSource>();
        private readonly object edgeLock = new object();
        private bool drivingEdges;
        private ulong observedTime;

        [ThreadStatic]
        private static PinChange currentChange;
        // Level at the pad, and the levels seen by input and interrupt logic.
        private ulong padLevel;
        private ulong inputLevel;
        private ulong interruptLevel;
        private ulong pullDown;
        private ulong pullUp;
        private ulong forcedOutputDisable;
        private ulong inputEnable;
        private ulong isolation;
        // Pad values written while ISO holds them, they reach the pad when it is cleared
        // Output latched by ISO, after OUTOVER and OEOVER
        private ulong isolatedOutputEnable;
        private ulong isolatedDriven;
        private ulong isolatedLevel;
        private ulong isolationWarned;
        // Pulls of the board, not of the pad: kept over a reset, not held by ISO
        private ulong boardPull;
        private ulong boardPullLevel;
        private ulong writtenPullDown;
        private ulong writtenPullUp;
        private ulong writtenInputEnable;
        private ulong inputOverrideInverse;
        private ulong inputOverrideLow;
        private ulong inputOverrideHigh;
        private ulong irqOverrideInverse;
        private ulong irqOverrideLow;
        private ulong irqOverrideHigh;

        private ulong outputOverrideInverse;
        private ulong outputOverrideLow;
        private ulong outputOverrideHigh;
        private ulong outputEnableOverrideInverse;
        private ulong outputEnableOverrideDisable;
        private ulong outputEnableOverrideEnable;

        // Indexed by RpGpioFunction
        private readonly ulong[] functionBitmasks;
        private readonly List<Action<int, RpGpioFunction>> functionSelectCallbacks;
        private readonly List<Action> resetCallbacks = new List<Action>();
        private readonly RpGpioFunction[,] pinMapping;
        private const int FunctionSelectNull = 0x1f;

        private readonly ulong[][] irqProc;
        private readonly ulong[][] irqForced;
        private readonly ulong[] irqAsserted;
        private ulong edgeLowState;
        private ulong edgeHighState;
    }

}
