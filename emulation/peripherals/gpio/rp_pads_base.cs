/**
 * rp_pads_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.GPIOPort
{

    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public abstract class RpPadsBase : RP2040PeripheralBase, IBlockResettable, IAccessibleInReset, IKnownSize
    {
        // One entry per pad register. A negative pin denotes a pad without a GPIO,
        // such as SWCLK, SWD or GPIO30-47 of RP2350A.
        protected struct PadDefinition
        {
            public PadDefinition(long offset, int pin, uint resetValue, bool hasIsolation = false)
            {
                Offset = offset;
                Pin = pin;
                ResetValue = resetValue;
                HasIsolation = hasIsolation;
            }

            public long Offset { get; }
            public int Pin { get; }
            public uint ResetValue { get; }
            public bool HasIsolation { get; }
        }

        protected RpPadsBase(IMachine machine, RpGpioBase gpio, ulong address, IReadOnlyList<PadDefinition> pads)
            : base(machine, address)
        {
            this.gpio = gpio;
            this.pads = pads;
            DefineRegisters();
            Reset();
            // GPIO reset restores its own pull defaults first. Apply the pad table
            // afterwards as well, independently of the peripheral reset order.
            gpio.SubscribeOnReset(ApplyResetValues);
        }

        public override void Reset()
        {
            base.Reset();
            voltageSelect = false;
            PadsVoltage = 3.3;
            ApplyResetValues();
        }

        // PADS_BANK0 or PADS_QSPI alone, by RESETS. ISO is not reset, measured on RP2350 (tests/hardware/resets_questions).
        // The other fields get their reset values, and the pulls act again: a pin that is not driven follows them.
        public void ResetBlock()
        {
            var isolated = new bool[pads.Count];
            for (var i = 0; i < pads.Count; ++i)
            {
                isolated[i] = pads[i].HasIsolation && isolation[i].Value;
            }
            RegistersCollection.Reset();
            voltageSelect = false;
            PadsVoltage = 3.3;
            for (var i = 0; i < pads.Count; ++i)
            {
                var pad = pads[i];
                if (pad.HasIsolation)
                {
                    isolation[i].Value = isolated[i];
                }
                if (pad.Pin < 0)
                {
                    continue;
                }
                gpio.SetPadControls(pad.Pin, (pad.ResetValue & PadPde) != 0, (pad.ResetValue & PadPue) != 0,
                    (pad.ResetValue & PadOd) != 0, (pad.ResetValue & PadIe) != 0, applyPulls: true);
                gpio.SetIsolation(pad.Pin, isolated[i]);
            }
        }

        // RESETS holds the pads in reset: the registers read their reset values and only ISO can be written. Measured on
        // RP2350, its bootrom isolates all pads this way.
        public bool InReset { get; set; }

        // A pad register is written as a whole word. The field callbacks of
        // PDE, PUE and OD are no-ops, so the whole value is applied here, once,
        // before the stored fields (drive, IE, ISO) are written below.
        public override void WriteDoubleWord(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, value);
                return;
            }
            ApplyPadWrite(offset, value);
            base.WriteDoubleWord(offset, value);
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) ^ value);
                return;
            }
            ApplyPadWrite(offset, RegistersCollection.Read(offset) ^ value);
            base.WriteDoubleWordXor(offset, value);
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) | value);
                return;
            }
            ApplyPadWrite(offset, RegistersCollection.Read(offset) | value);
            base.WriteDoubleWordSet(offset, value);
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) & ~value);
                return;
            }
            ApplyPadWrite(offset, RegistersCollection.Read(offset) & ~value);
            base.WriteDoubleWordClear(offset, value);
        }

        public override void WriteByte(long offset, byte value)
        {
            long aligned = offset - (offset % 4);
            uint merged = (RegistersCollection.Read(aligned) & ~(0xFFu << ((int)(offset % 4) * 8)))
                | ((uint)value << ((int)(offset % 4) * 8));
            if (InReset)
            {
                WriteInReset(aligned, merged);
                return;
            }
            ApplyPadWrite(aligned, merged);
            base.WriteByte(offset, value);
        }

        public override void WriteWord(long offset, ushort value)
        {
            long aligned = offset - (offset % 4);
            uint merged = (RegistersCollection.Read(aligned) & ~(0xFFFFu << ((int)(offset % 4) * 8)))
                | ((uint)value << ((int)(offset % 4) * 8));
            if (InReset)
            {
                WriteInReset(aligned, merged);
                return;
            }
            ApplyPadWrite(aligned, merged);
            base.WriteWord(offset, value);
        }

        private void WriteInReset(long offset, uint value)
        {
            var writable = 0u;
            for (var i = 0; i < pads.Count; ++i)
            {
                if (pads[i].Offset == offset && pads[i].HasIsolation)
                {
                    writable = PadIso;
                    isolation[i].Value = (value & PadIso) != 0;
                    if (pads[i].Pin >= 0)
                    {
                        gpio.SetIsolation(pads[i].Pin, (value & PadIso) != 0);
                    }
                    break;
                }
            }
            if (((RegistersCollection.Read(offset) ^ value) & ~writable) != 0)
            {
                this.Log(LogLevel.Warning, "Write of 0x{0:X} to offset 0x{1:X} is lost, the pads are in reset", value, offset);
            }
        }

        private void ApplyPadWrite(long offset, uint value)
        {
            for (var i = 0; i < pads.Count; ++i)
            {
                if (pads[i].Offset == offset && pads[i].Pin >= 0)
                {
                    gpio.SetPadControls(pads[i].Pin, (value & PadPde) != 0,
                        (value & PadPue) != 0, (value & PadOd) != 0, (value & PadIe) != 0);
                    gpio.SetIsolation(pads[i].Pin, (value & PadIso) != 0);
                    return;
                }
            }
        }

        private void ApplyResetValues()
        {
            for (var i = 0; i < pads.Count; ++i)
            {
                var pad = pads[i];
                if (pad.Pin < 0)
                {
                    continue;
                }
                gpio.SetPadControls(pad.Pin, (pad.ResetValue & PadPde) != 0,
                    (pad.ResetValue & PadPue) != 0, (pad.ResetValue & PadOd) != 0,
                    (pad.ResetValue & PadIe) != 0);
                gpio.SetIsolation(pad.Pin, (pad.ResetValue & PadIso) != 0);
            }
        }

        private void DefineRegisters()
        {
            RegistersCollection.DefineRegister(0)
                .WithFlag(0, valueProviderCallback: _ => voltageSelect,
                    writeCallback: (_, value) =>
                    {
                        voltageSelect = value;
                        PadsVoltage = value ? 1.8 : 3.3;
                    }, name: "VOLTAGE_SELECT")
                .WithReservedBits(1, 31);

            slewFast = new IFlagRegisterField[pads.Count];
            schmitt = new IFlagRegisterField[pads.Count];
            storedPullDown = new IFlagRegisterField[pads.Count];
            storedPullUp = new IFlagRegisterField[pads.Count];
            drive = new IValueRegisterField[pads.Count];
            inputEnable = new IFlagRegisterField[pads.Count];
            storedOutputDisable = new IFlagRegisterField[pads.Count];
            isolation = new IFlagRegisterField[pads.Count];

            for (var i = 0; i < pads.Count; ++i)
            {
                var definition = pads[i];
                var pin = definition.Pin;
                var register = RegistersCollection.DefineRegister(definition.Offset, definition.ResetValue)
                    .WithFlag(0, out slewFast[i], name: "SLEWFAST")
                    .WithFlag(1, out schmitt[i], name: "SCHMITT");

                if (pin >= 0)
                {
                    // The whole register is written atomically below. Field
                    // callbacks must not apply one pull before the other one.
                    register.WithFlag(2, valueProviderCallback: _ => gpio.GetPullDown(pin),
                            writeCallback: (_, __) => { }, name: "PDE")
                        .WithFlag(3, valueProviderCallback: _ => gpio.GetPullUp(pin),
                            writeCallback: (_, __) => { }, name: "PUE");
                }
                else
                {
                    register.WithFlag(2, out storedPullDown[i], name: "PDE")
                        .WithFlag(3, out storedPullUp[i], name: "PUE");
                }

                register.WithValueField(4, 2, out drive[i], name: "DRIVE")
                    .WithFlag(6, out inputEnable[i], name: "IE");

                if (pin >= 0)
                {
                    register.WithFlag(7, valueProviderCallback: _ => gpio.IsPinOutputForcedDisabled(pin),
                        writeCallback: (_, __) => { }, name: "OD");
                    // PDE, PUE, OD and IE are applied atomically in WriteDoubleWord
                    // below; a register write callback only sees one field at a time
                }
                else
                {
                    register.WithFlag(7, out storedOutputDisable[i], name: "OD");
                }

                if (definition.HasIsolation)
                {
                    register.WithFlag(8, out isolation[i], name: "ISO")
                        .WithReservedBits(9, 23);
                }
                else
                {
                    register.WithReservedBits(8, 24);
                }
            }
        }

        public double PadsVoltage { get; private set; }

        private const uint PadPde = 0x4;
        private const uint PadPue = 0x8;
        private const uint PadOd = 0x80;
        private const uint PadIe = 0x40;
        private const uint PadIso = 0x100;

        private readonly RpGpioBase gpio;
        private readonly IReadOnlyList<PadDefinition> pads;

        private IFlagRegisterField[] slewFast;
        private IFlagRegisterField[] schmitt;
        private IFlagRegisterField[] storedPullDown;
        private IFlagRegisterField[] storedPullUp;
        private IValueRegisterField[] drive;
        private IFlagRegisterField[] inputEnable;
        private IFlagRegisterField[] storedOutputDisable;
        private IFlagRegisterField[] isolation;

        private bool voltageSelect;
    }

}
