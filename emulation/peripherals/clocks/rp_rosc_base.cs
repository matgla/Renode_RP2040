/**
 * rp_rosc_base.cs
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
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Ring oscillator shared by RP2040 and RP2350. The register layout is the
    // same except RP2350 has a RANDOM register at 0x0c (the others are 4
    // higher), a 16-bit COUNT and DS0_RANDOM/DS1_RANDOM in FREQA. The
    // frequency is a model: the absolute value is not characterised in the
    // datasheets either, only the register behaviour (range, divider, drive
    // strength as popcount) follows them.
    public abstract class RpRoscBase : RP2040PeripheralBase
    {
        protected RpRoscBase(Machine machine, ulong address, bool rp2350) : base(machine, address)
        {
            this.rp2350 = rp2350;
            this.Frequency = 8000000;
            this.freqRange = ResetRange;
            this.writtenRange = ResetRange;
            this.Enabled = true;
            this.enableFlag = 0xfab;
            this.ds = new byte[8];
            this.scheduledDs = new byte[8];
            this.freqaPasswd = 0;
            this.freqbPasswd = 0;
            this.div = (ushort)ResetDiv;
            this.writtenDiv = (ushort)(DivBase + ResetDiv);
            this.phaseFlip = false;
            this.phaseShift = 0;
            this.phaseEnable = true;
            this.phasePasswd = 0;
            this.stable = true;
            // the reset values of CTRL, FREQA, FREQB and PHASE are not valid ones
            this.badwrite = true;
            this.holdsInvalid = true;
            this.dormant = 0x77616b65;
            this.count = new LimitTimer(machine.ClockSource, Frequency, this, "ROSC_COUNT", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            this.count.Value = 0;
            this.random = new Random();
            this.randomSeed = 0x3f04b16d;
            this.users = new List<Action>();
            DefineRegisters();
            CalculateFrequency();
        }

        public override void Reset()
        {
            base.Reset();
            this.freqRange = ResetRange;
            this.writtenRange = ResetRange;
            this.Enabled = true;
            this.enableFlag = 0xfab;
            for (int i = 0; i < ds.Length; ++i)
            {
                ds[i] = 0;
                scheduledDs[i] = 0;
            }
            this.freqaPasswd = 0;
            this.freqbPasswd = 0;
            this.div = (ushort)ResetDiv;
            this.writtenDiv = (ushort)(DivBase + ResetDiv);
            this.phaseFlip = false;
            this.phaseShift = 0;
            this.phaseEnable = true;
            this.phasePasswd = 0;
            this.stable = true;
            // the reset values of CTRL, FREQA, FREQB and PHASE are not valid ones
            this.badwrite = true;
            this.holdsInvalid = true;
            this.dormant = 0x77616b65;
            this.randomSeed = 0x3f04b16d;
            randomFlags[0] = true;
            randomFlags[1] = true;
            this.count.Enabled = false;
            this.count.Value = 0;
            CalculateFrequency();
            UpdateUsers();
        }

        // BADWRITE. Measured on RP2350: only a 1 clears it, unlike FIFO_ST, also WC
        protected override uint WriteOneToClearMask(long offset)
        {
            return offset == (long)Registers.STATUS + (rp2350 ? 4 : 0) ? 1u << 24 : 0;
        }

        public void RegisterClient(Action callback)
        {
            users.Add(callback);
        }

        // BADWRITE is set when the first of the registers gets an invalid value.
        // It is not set again until all of them are valid. Measured on RP2350.
        // Called once per register write, when all its fields are stored.
        private void UpdateBadwrite()
        {
            var invalid = !IsValidRange(writtenRange) || (enableFlag != 0xd1e && enableFlag != 0xfab)
                || freqaPasswd != FreqPasswd || freqbPasswd != FreqPasswd || phasePasswd != PhasePasswd
                || writtenDiv < DivBase || writtenDiv > DivBase + DivMax
                || (dormant != DormantValue && dormant != WakeValue);
            badwrite |= invalid && !holdsInvalid;
            holdsInvalid = invalid;
        }

        protected void UpdateUsers()
        {
            foreach (var a in users)
            {
                a();
            }
        }

        // Frequency of the stages in the loop: LOW 8 stages, MEDIUM 6, HIGH 4,
        // TOOHIGH 2, so the range ratios are 1, 4/3, 2 and 4. Drive strength
        // is the popcount of the DS field, higher popcount gives a higher
        // frequency with a diminishing effect.
        private void CalculateFrequency()
        {
            var (first, count) = StageRange();
            double factor = 1;
            for (int i = first; i < first + count; ++i)
            {
                factor *= StageFactor(Popcount(ds[i]));
            }
            Frequency = (ulong)(BaseFrequency * factor / (count * div));
            this.count.Frequency = Frequency;
            this.Log(LogLevel.Info, "Setting ROSC frequency to: {0}MHz", Frequency / 1000000);
        }

        private static double StageDelay(int popcount)
        {
            return 1.024 + ((0.0005 * popcount - 7) / (0.6 * popcount + 3) / 7.2);
        }

        private static double StageFactor(int popcount)
        {
            return StageDelay(popcount) / StageDelay(0);
        }

        private static int Popcount(byte value)
        {
            var count = 0;
            for (var bit = 0; bit < 3; ++bit)
            {
                count += (value >> bit) & 1;
            }
            return count;
        }

        private (int first, int count) StageRange()
        {
            switch (freqRange)
            {
                case 0xfa4: return (0, 8); // LOW
                case 0xfa5: return rp2350 ? (0, 6) : (2, 6); // MEDIUM
                case 0xfa7: return rp2350 ? (0, 4) : (4, 4); // HIGH
                case 0xfa6: return rp2350 ? (0, 2) : (6, 2); // TOOHIGH
                default: return (0, 8);
            }
        }

        private bool IsValidRange(ushort value)
        {
            // The reset value 0xaa0 is not valid, also when it is written back
            // (rosc_disable() of the SDK does it). Measured on RP2350.
            return value == 0xfa4 || value == 0xfa5 || value == 0xfa6 || value == 0xfa7;
        }

        private void DefineRegisters()
        {
            Registers.CTRL.Define(this)
                .WithValueField(0, 12, valueProviderCallback: _ => writtenRange,
                    writeCallback: (_, value) =>
                    {
                        // an invalid setting reads back, but the previous one is used
                        writtenRange = (ushort)value;
                        if (IsValidRange(writtenRange))
                        {
                            freqRange = writtenRange;
                        }
                        CalculateFrequency();
                        UpdateUsers();
                    }, name: "ROSC_CTRL_FREQ_RANGE")
                .WithValueField(12, 12, valueProviderCallback: _ => enableFlag,
                    writeCallback: (_, value) =>
                    {
                        enableFlag = (ushort)value;
                        // an invalid code enables the oscillator
                        Enabled = enableFlag != 0xd1e;
                        stable = Enabled;
                        UpdateUsers();
                    }, name: "ROSC_CTRL_ENABLE")
                .WithReservedBits(24, 8)
                .WithWriteCallback((_, __) => UpdateBadwrite());

            DefineFreq(Registers.FREQA, 0, hasRandom: rp2350);
            DefineFreq(Registers.FREQB, 4, hasRandom: false);

            if (rp2350)
            {
                Registers.RANDOM.Define(this)
                    .WithValueField(0, 32, valueProviderCallback: _ => randomSeed,
                        writeCallback: (_, value) => randomSeed = (uint)value, name: "ROSC_RANDOM_SEED");
            }

            RegistersCollection.DefineRegister((long)Registers.DORMANT + (rp2350 ? 4 : 0))
                .WithValueField(0, 32, valueProviderCallback: _ => dormant,
                    writeCallback: (_, value) =>
                    {
                        // an invalid write reads back and selects WAKE
                        dormant = (uint)value;
                        if (dormant == DormantValue)
                        {
                            this.Log(LogLevel.Warning, "ROSC DORMANT selected: the chip is not stopped, wake-up is not modelled");
                        }
                        UpdateBadwrite();
                    }, name: "ROSC_DORMANT");

            RegistersCollection.DefineRegister((long)Registers.DIV + (rp2350 ? 4 : 0))
                .WithValueField(0, DivWidth, valueProviderCallback: _ => writtenDiv,
                    writeCallback: (_, value) =>
                    {
                        writtenDiv = (ushort)value;
                        var raw = (int)value - DivBase;
                        if (raw == 0)
                        {
                            div = (ushort)DivZero;
                        }
                        else if (raw >= 1 && raw <= DivMax)
                        {
                            div = (ushort)raw;
                        }
                        else
                        {
                            div = (ushort)DivInvalid;
                        }
                        UpdateBadwrite();
                        CalculateFrequency();
                        UpdateUsers();
                    }, name: "ROSC_DIV")
                .WithReservedBits(DivWidth, 32 - DivWidth);

            RegistersCollection.DefineRegister((long)Registers.PHASE + (rp2350 ? 4 : 0))
                .WithValueField(0, 2, valueProviderCallback: _ => phasePasswd == PhasePasswd ? phaseShift : 0u,
                    writeCallback: (_, value) => phaseShift = (byte)value,
                    name: "ROSC_PHASE_SHIFT")
                .WithFlag(2, valueProviderCallback: _ => phaseFlip,
                    writeCallback: (_, value) => phaseFlip = value,
                    name: "ROSC_PHASE_FLIP")
                .WithFlag(3, valueProviderCallback: _ => phaseEnable,
                    writeCallback: (_, value) => phaseEnable = value,
                    name: "ROSC_PHASE_ENABLE")
                .WithValueField(4, 8, valueProviderCallback: _ => phasePasswd,
                    writeCallback: (_, value) => phasePasswd = (byte)value, name: "ROSC_PHASE_PASSWD")
                .WithReservedBits(12, 20)
                .WithWriteCallback((_, __) => UpdateBadwrite());

            RegistersCollection.DefineRegister((long)Registers.STATUS + (rp2350 ? 4 : 0))
                .WithReservedBits(0, 12)
                .WithFlag(12, FieldMode.Read,
                    valueProviderCallback: _ => Enabled,
                    name: "ROSC_STATUS_ENABLED")
                .WithReservedBits(13, 3)
                .WithFlag(16, FieldMode.Read, valueProviderCallback: _ => Enabled,
                    name: "ROSC_DIV_RUNNING")
                .WithReservedBits(17, 7)
                .WithFlag(24, FieldMode.Read | FieldMode.Write,
                    valueProviderCallback: _ => badwrite,
                    writeCallback: (_, value) =>
                    {
                        if (value)
                        {
                            badwrite = false;
                        }
                    },
                    name: "ROSC_STATUS_BADWRITE")
                .WithReservedBits(25, 6)
                .WithFlag(31, FieldMode.Read, valueProviderCallback: _ => stable);

            RegistersCollection.DefineRegister((long)Registers.RANDOMBIT + (rp2350 ? 4 : 0))
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => (bool)((random.Next() & 1) != 0),
                    name: "ROSC_RANDOMBIT")
                .WithReservedBits(1, 31);

            RegistersCollection.DefineRegister((long)Registers.COUNT + (rp2350 ? 4 : 0))
                .WithValueField(0, CountWidth, valueProviderCallback: _ => count.Enabled ? count.Value : 0, // a finished LimitTimer returns its limit
                    writeCallback: (_, value) =>
                    {
                        count.Value = value;
                        count.Enabled = true;
                    }, name: "ROSC_COUNT")
                .WithReservedBits(CountWidth, 32 - CountWidth);
        }

        private void DefineFreq(Registers register, int firstStage, bool hasRandom)
        {
            var reg = register.Define(this);
            for (var stage = 0; stage < 4; ++stage)
            {
                var id = firstStage + stage;
                var offset = stage * 4;
                reg = reg.WithValueField(offset, 3, valueProviderCallback: _ => ds[id],
                    writeCallback: (_, value) => scheduledDs[id] = (byte)value, name: register.ToString() + "_DS" + id);
                if (hasRandom && stage < 2)
                {
                    var randomId = id;
                    reg = reg.WithFlag(offset + 3, valueProviderCallback: _ => randomFlags[randomId],
                        writeCallback: (_, value) => randomFlags[randomId] = value, name: register.ToString() + "_DS" + id + "_RANDOM");
                }
                else
                {
                    reg = reg.WithReservedBits(offset + 3, 1);
                }
            }
            reg.WithValueField(16, 16, valueProviderCallback: _ => register == Registers.FREQA ? freqaPasswd : freqbPasswd,
                writeCallback: (_, value) =>
                {
                    if (register == Registers.FREQA)
                    {
                        freqaPasswd = (ushort)value;
                    }
                    else
                    {
                        freqbPasswd = (ushort)value;
                    }
                    if (value == FreqPasswd)
                    {
                        for (int i = firstStage; i < firstStage + 4; ++i)
                        {
                            ds[i] = scheduledDs[i];
                        }
                    }
                    else
                    {
                        for (int i = firstStage; i < firstStage + 4; ++i)
                        {
                            ds[i] = 0;
                        }
                    }
                    UpdateBadwrite();
                    CalculateFrequency();
                    UpdateUsers();
                }, name: register.ToString() + "_PASSWD");
        }

        private enum Registers
        {
            CTRL = 0x00,
            FREQA = 0x04,
            FREQB = 0x08,
            RANDOM = 0x0c,
            DORMANT = 0x0c,
            DIV = 0x10,
            PHASE = 0x14,
            STATUS = 0x18,
            RANDOMBIT = 0x1c,
            COUNT = 0x20,
        }

        public ulong Frequency { get; private set; }
        public bool Enabled { get; private set; }

        private readonly bool rp2350;
        private ulong BaseFrequency => rp2350 ? 704000000ul : 803163520ul;
        private int ResetDiv => rp2350 ? 8 : 16;
        private int DivBase => rp2350 ? 0xaa00 : 0xaa0;
        private int DivMax => rp2350 ? 255 : 31;
        private int DivZero => rp2350 ? 256 : 32;
        private int DivInvalid => rp2350 ? 256 : 31;
        private int DivWidth => rp2350 ? 16 : 12;
        private int CountWidth => rp2350 ? 16 : 8;

        private const ushort ResetRange = 0xaa0;
        private const ushort FreqPasswd = 0x9696;
        private const ushort PhasePasswd = 0xaa;
        private const uint DormantValue = 0x636f6d61;
        private const uint WakeValue = 0x77616b65;
        private ushort freqRange;
        private ushort writtenRange;
        private ushort enableFlag;
        private byte[] ds;
        private byte[] scheduledDs;
        private readonly bool[] randomFlags = { true, true, false, false, false, false, false, false };
        private ushort freqaPasswd;
        private ushort freqbPasswd;
        private ushort div;
        private ushort writtenDiv;
        private ushort phasePasswd;
        private byte phaseShift;
        private bool phaseFlip;
        private bool phaseEnable;
        private bool badwrite;
        private bool holdsInvalid;
        private bool stable;
        private uint dormant;
        private uint randomSeed;
        private LimitTimer count;
        private Random random;
        private List<Action> users;
    }
}
