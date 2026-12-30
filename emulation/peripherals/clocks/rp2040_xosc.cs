/**
 * rp2040_xosc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */


using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Time;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{

    public class RP2040XOSC : RP2040PeripheralBase
    {
        private enum Registers
        {
            CTRL = 0x00,
            STATUS = 0x04,
            DORMANT = 0x08,
            STARTUP = 0x0c,
        }

        // RP2350 has 16 bit COUNT register at 0x10, an invalid ENABLE code
        // retains the previous value and FREQ_RANGE 0xaa1-0xaa3 are valid.
        public RP2040XOSC(Machine machine, ulong frequency, ulong address, long countOffset = 0x1c, int countWidth = 8, bool rp2350 = false) : base(machine, address)
        {
            this.countOffset = countOffset;
            this.countWidth = countWidth;
            this.rp2350 = rp2350;
            this.Frequency = frequency;

            this.Enabled = false;
            this.stable = false;
            this.badwrite = false;
            this.dormant = 0x77616b65;
            this.x4 = false;
            this.delay = 0xc4;
            this.freqRange = 0xaa0;
            this.count = new LimitTimer(machine.ClockSource, Frequency, this, "XOSC_COUNT", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            this.count.Value = 0;
            this.users = new List<Action>();

            DefineRegisters();
        }

        public override void Reset()
        {
            base.Reset();
            this.Enabled = false;
            this.stable = false;
            this.badwrite = false;
            this.dormant = 0x77616b65;
            this.x4 = false;
            this.delay = 0xc4;
            this.enableFlag = 0;
            this.freqRange = 0xaa0;
            this.count.Enabled = false;
            this.count.Value = 0;
            UpdateUsers();
        }

        // BADWRITE. WC is assumed to need a 1 (Q3 of the clocks plan): it is not
        // measured, and FIFO_ST of RP2350, also WC, is cleared by any write.
        protected override uint WriteOneToClearMask(long offset)
        {
            return offset == (long)Registers.STATUS ? 1u << 24 : 0;
        }

        public void RegisterClient(Action callback)
        {
            users.Add(callback);
        }

        private void UpdateUsers()
        {
            foreach (var a in users)
            {
                a();
            }
        }
        private void DefineRegisters()
        {
            Registers.CTRL.Define(this)
                .WithValueField(0, 12, valueProviderCallback: _ => freqRange,
                    writeCallback: (_, value) =>
                    {
                        if (value == 0xaa0 || (rp2350 && (value == 0xaa1 || value == 0xaa2 || value == 0xaa3)))
                        {
                            freqRange = (ushort)value;
                        }
                        else
                        {
                            // an invalid setting retains the previous value
                            badwrite = true;
                        }
                    }, name: "XOSC_CTRL_FREQ_RANGE")
                .WithValueField(12, 12, valueProviderCallback: _ => enableFlag,
                    writeCallback: (_, value) =>
                    {
                        if (value != 0xd1e && value != 0xfab)
                        {
                            badwrite = true;
                            if (rp2350)
                            {
                                // an invalid setting retains the previous value
                                UpdateUsers();
                                return;
                            }
                            // an invalid setting enables the oscillator
                            enableFlag = (ushort)value;
                            stable = true;
                            Enabled = true;
                        }
                        else
                        {
                            enableFlag = (ushort)value;
                            if (enableFlag == 0xfab)
                            {
                                // simulation have always stable clock :)
                                stable = true;
                                Enabled = true;
                            }
                            else
                            {
                                stable = false;
                                Enabled = false;
                            }
                        }
                        UpdateUsers();
                    }, name: "XOSC_CTRL_ENABLE")
                .WithReservedBits(24, 8);


            Registers.STATUS.Define(this)
                .WithValueField(0, 2, FieldMode.Read,
                    valueProviderCallback: _ => (ulong)(freqRange & 3),
                    name: "XOSC_STATUS_FREQ_RANGE")
                .WithReservedBits(2, 10)
                .WithFlag(12, FieldMode.Read,
                    valueProviderCallback: _ => Enabled,
                    name: "XOSC_STATUS_ENABLED")
                .WithReservedBits(13, 11)
                .WithFlag(24, FieldMode.Read | FieldMode.Write,
                    valueProviderCallback: _ => badwrite,
                    writeCallback: (_, value) =>
                    {
                        if (value)
                        {
                            badwrite = false;
                        }
                    },
                    name: "XOSC_STATUS_BADWRITE")
                .WithReservedBits(25, 6)
                .WithFlag(31, FieldMode.Read, valueProviderCallback: _ => stable);

            Registers.DORMANT.Define(this)
                .WithValueField(0, 32, valueProviderCallback: _ => dormant,
                    writeCallback: (_, value) =>
                    {
                        if (value == 0x636f6d61)
                        {
                            dormant = (uint)value;
                            this.Log(LogLevel.Warning, "XOSC DORMANT selected: the chip is not stopped, wake-up is not modelled");
                        }
                        else if (value == 0x77616b65)
                        {
                            dormant = (uint)value;
                        }
                        else
                        {
                            // an invalid write selects WAKE
                            dormant = 0x77616b65;
                            badwrite = true;
                        }
                    }, name: "XOSC_DORMANT");

            Registers.STARTUP.Define(this)
                .WithValueField(0, 14, valueProviderCallback: _ => delay,
                    writeCallback: (_, value) => delay = (uint)value,
                    name: "XOSC_STARTUP_DELAY")
                .WithReservedBits(14, 6)
                .WithFlag(20, valueProviderCallback: _ => x4,
                    writeCallback: (_, value) => x4 = value)
                .WithReservedBits(21, 11);

            RegistersCollection.DefineRegister(countOffset)
                .WithValueField(0, countWidth, valueProviderCallback: _ => count.Enabled && count.Value > 0 ? (ulong)1 : 0ul,
                    writeCallback: (_, value) =>
                    {
                        if (value == 0)
                        {
                            count.Value = 0;
                            count.Enabled = false;
                        }
                        else
                        {
                            // count values below 4 are treated as 4
                            count.Value = value < 4 ? 4 : value;
                            count.Enabled = true;
                        }
                    }, name: "XOSC_COUNT")
                .WithReservedBits(countWidth, 32 - countWidth);

        }

        public ulong Frequency { get; private set; }

        private readonly long countOffset;
        private readonly int countWidth;
        private readonly bool rp2350;
        private ushort freqRange;
        public bool Enabled { get; private set; }

        private bool badwrite;
        private bool stable;
        private ushort enableFlag;
        private uint dormant;
        private uint delay;
        private bool x4;
        private LimitTimer count;
        private List<Action> users;
    }
}
