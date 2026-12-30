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

        // RP2350 has 16 bit COUNT register at 0x10
        public RP2040XOSC(Machine machine, ulong frequency, ulong address, long countOffset = 0x1c, int countWidth = 8) : base(machine, address)
        {
            this.countOffset = countOffset;
            this.countWidth = countWidth;
            this.Frequency = frequency;

            this.Enabled = false;
            this.stable = false;
            this.badwrite = false;
            this.dormant = 0x77616b65;
            this.x4 = false;
            this.delay = 0xc4;
            this.count = new LimitTimer(machine.ClockSource, Frequency, this, "XOSC_COUNT", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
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
            this.count.Enabled = false;
            UpdateUsers();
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
                .WithValueField(0, 12, valueProviderCallback: _ => 0xaa0,
                    writeCallback: (_, value) =>
                    {
                        if (value != 0xaa0 && value != 0xaa1 && value != 0xaa2 && value != 0xaa3)
                        {
                            badwrite = true;
                        }
                    }, name: "XOSC_CTRL_FREQ_RANGE")
                .WithValueField(12, 12, valueProviderCallback: _ => enableFlag,
                    writeCallback: (_, value) =>
                    {
                        enableFlag = (ushort)value;
                        if (value != 0xd1e && value != 0xfab)
                        {
                            badwrite = true;
                        }

                        if (enableFlag == 0xfab)
                        {
                            // simulation have always stable clock :)
                            stable = true;
                            Enabled = true;
                        }
                        else if (enableFlag == 0xd1e)
                        {
                            stable = false;
                            Enabled = false;
                        }
                        UpdateUsers();
                    }, name: "XOSC_CTRL_ENABLE")
                .WithReservedBits(24, 8);


            Registers.STATUS.Define(this)
                .WithValueField(0, 2, FieldMode.Read,
                    valueProviderCallback: _ => 0,
                    name: "XOSC_STATUS_FREQ_RANGE")
                .WithReservedBits(2, 10)
                .WithFlag(12, FieldMode.Read,
                    valueProviderCallback: _ => Enabled,
                    name: "XOSC_STATUS_ENABLED")
                .WithReservedBits(13, 11)
                .WithFlag(24, FieldMode.Read | FieldMode.Write,
                    valueProviderCallback: _ => badwrite,
                    writeCallback: (_, value) => badwrite = false,
                    name: "XOSC_STATUS_BADWRITE")
                .WithReservedBits(25, 6)
                .WithFlag(31, FieldMode.Read, valueProviderCallback: _ => stable);

            Registers.DORMANT.Define(this)
                .WithValueField(0, 32, valueProviderCallback: _ => dormant,
                    writeCallback: (_, value) =>
                    {
                        dormant = (uint)value;
                        if (value != 0x636f6d61 && value != 0x77616b65)
                        {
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
                .WithValueField(0, countWidth, valueProviderCallback: _ => count.Value,
                    writeCallback: (_, value) =>
                    {
                        count.Value = value;
                        count.Enabled = true;
                    }, name: "XOSC_DELAY")
                .WithReservedBits(countWidth, 32 - countWidth);

        }

        public ulong Frequency { get; private set; }

        private readonly long countOffset;
        private readonly int countWidth;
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
