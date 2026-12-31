/**
 * rp2040_watchdog.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Time;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Logging;
using System.Linq;
using System;

namespace Antmicro.Renode.Peripherals.Timers
{

    // Tells whether a reboot by the watchdog is a reset of chip level
    public interface IWatchdogResetLevel
    {
        bool IsChipLevel { get; }
    }

    // RP2040 watchdog with its own tick generator (TICK register). RP2350 watchdog is the
    // same except the tick comes from the TICKS block, which is passed as ticks.
    public class RP2040Watchdog : RP2040PeripheralBase
    {
        public RP2040Watchdog(Machine machine, ulong address, IRPClocks clocks, RP2350Ticks ticks = null) : base(machine, address)
        {
            // tick is 1us always according to datasheet
            // but due to errata ticks are incremented twice instead of once, so easiest way
            // is to just multiply frequency by two
            timer = new LimitTimer(machine.ClockSource, 2000000, this, "WATCHDOG", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            timer.LimitReached += TimeoutReboot;
            this.clocks = clocks;
            scratch = new uint[8];
            forced = false;
            rebootedByTimer = false;
            this.ticks = ticks;
            DefineRegisters();
            Reset();
            if (ticks == null)
            {
                clocks.OnRefClockChange(_ => UpdateTimerFrequency());
            }
            else
            {
                ticks.OnTickChange(RP2350Ticks.Generator.Watchdog, UpdateTickFrequency);
            }
        }

        public override void Reset()
        {
            base.Reset();
            timer.Enabled = false;
            timer.Limit = 0;
            timer.Value = 0;
            enabled = false;
            // A reset by the watchdog keeps REASON and the scratch registers, so that
            // the bootrom can vector boot and firmware can read the reason. A reset
            // by the RUN pin ("machine Reset") clears them, a reset of chip level selected in
            // POWMAN of RP2350 does it, too. SRAM is kept in all cases.
            if (!IsRebooting || IsChipLevelReboot)
            {
                forced = false;
                rebootedByTimer = false;
                Array.Clear(scratch, 0, scratch.Length);
            }
            // no tick until TICK is written (RP2040, CYCLES = 0) or TICKS reports one (RP2350)
            tickStopped = true;
            NotifyTick();
        }

        // True while the machine is reset by the watchdog, for registers that such a reset keeps
        public bool IsRebooting { get; private set; }

        // The reboot resets the whole chip. Fixed before the reset, which changes the registers
        // that select the level
        public bool IsChipLevelReboot => IsRebooting && chipLevelReboot;

        // Set by POWMAN of RP2350, RP2040 has no levels
        public IWatchdogResetLevel ResetLevel { get; set; }

        // Tick output for the system timer (RP2040): clk_ref / CYCLES while
        // the tick generator is enabled, 0 otherwise. One tick per count;
        // the RP2040-E1 doubling applies only to the watchdog counter.
        public ulong TickFrequency => ticks == null && tickEnable.Value && cycles.Value != 0
            ? clocks.ReferenceClockFrequency / cycles.Value : 0;

        public void OnTickChange(Action<ulong> action)
        {
            tickSubscribers.Add(action);
        }

        private void NotifyTick()
        {
            if (ticks != null)
            {
                return;
            }
            var frequency = TickFrequency;
            foreach (var subscriber in tickSubscribers)
            {
                subscriber(frequency);
            }
        }

        private void UpdateTickFrequency(ulong frequency)
        {
            // RP2350: one tick per count, RP2040-E1 is fixed
            tickStopped = frequency == 0;
            if (!tickStopped)
            {
                timer.Frequency = frequency;
            }
            UpdateTimerEnabled();
        }

        private void UpdateTimerEnabled()
        {
            timer.Enabled = enabled && !tickStopped;
        }

        // RP2040: called when TICK is written or clk_ref changes
        private void UpdateTimerFrequency()
        {
            NotifyTick();
            // * 2 due to bug in RP2040, please check errrata RP2040-E1 inside datasheet
            var newFrequency = TickFrequency * 2;
            this.Log(LogLevel.Debug, "Changed frequency to: {0}", newFrequency);
            // no tick: ENABLE = 0, CYCLES = 0 or clk_ref stopped. The timer is
            // paused, LimitTimer does not accept frequency 0
            tickStopped = newFrequency == 0;
            if (!tickStopped)
            {
                timer.Frequency = newFrequency;
            }
            UpdateTimerEnabled();
        }
        private void DefineRegisters()
        {
            Registers.CTRL.Define(this)
                .WithValueField(0, 24, FieldMode.Read,
                    valueProviderCallback: _ =>
                    {
                        return timer.Value;
                    }, name: "TIME")
                .WithFlag(24, out pauseJtag, name: "PAUSE_JTAG")
                .WithFlag(25, out pauseDbg0, name: "PAUSE_DBG0")
                .WithFlag(26, out pauseDbg1, name: "PAUSE_DBG1")
                .WithReservedBits(27, 3)
                .WithFlag(30, writeCallback: (_, value) =>
                {
                    enabled = value;
                    UpdateTimerEnabled();
                    this.Log(LogLevel.Debug, "Watchdog enable: {0}", value);
                }, valueProviderCallback: _ => enabled, name: "ENABLED")
                .WithFlag(31, FieldMode.Write, writeCallback: (_, value) =>
                {
                    if (value)
                    {
                        forced = true;
                        rebootedByTimer = false;
                        Reboot();
                    }
                });
            Registers.LOAD.Define(this)
                .WithValueField(0, 24, valueProviderCallback: _ => timer.Value,
                    writeCallback: (_, value) => timer.Value = value, name: "LOAD")
                .WithReservedBits(24, 8);

            Registers.REASON.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => rebootedByTimer, name: "TIMER")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => forced, name: "FORCE")
                .WithReservedBits(2, 30);

            int scratchId = 0;
            foreach (Registers r in Enum.GetValues(typeof(Registers)))
            {
                if (r >= Registers.SCRATCH0 && r <= Registers.SCRATCH7)
                {
                    int id = scratchId;
                    r.Define(this)
                        .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                            valueProviderCallback: _ => scratch[id],
                            writeCallback: (_, value) => scratch[id] = (uint)value,
                            name: "SCRATCH" + id);
                    scratchId++;
                }
            }

            if (ticks != null)
            {
                return;
            }

            Registers.TICK.Define(this, 0x200)
                .WithValueField(0, 9, out cycles, name: "CYCLES")
                .WithFlag(9, out tickEnable, name: "ENABLE")
                .WithFlag(10, FieldMode.Read, valueProviderCallback: _ => TickFrequency != 0, name: "RUNNING")
                .WithValueField(11, 9, FieldMode.Read, valueProviderCallback: _ => 0, name: "COUNT")
                .WithReservedBits(20, 12)
                .WithWriteCallback((_, __) => UpdateTimerFrequency());

        }

        private void TimeoutReboot()
        {
            // limit event queued before the reset which disabled the watchdog
            if (!enabled)
            {
                return;
            }
            this.Log(LogLevel.Info, "Watchdog fired!");
            // one-shot timer is stopped now, chip reset clears ENABLE too
            enabled = false;
            rebootedByTimer = true;
            forced = false;
            Reboot();
        }
        private void Reboot()
        {
            var cpus = machine.SystemBus.GetCPUs().OfType<ICpuSupportingGdb>();
            foreach (var cpu in cpus)
            {
                if (cpu.DebuggerConnected && machine.SystemBus.GetCPUSlot(cpu) == 0 && pauseDbg0.Value)
                {
                    this.Log(LogLevel.Info, "Watchdog prevented: debugger on core 0");
                    return;
                }
                if (cpu.DebuggerConnected && machine.SystemBus.GetCPUSlot(cpu) == 1 && pauseDbg1.Value)
                {
                    this.Log(LogLevel.Info, "Watchdog prevented: debugger on core 1");
                    return;
                }
            }
            // timer may fire again before the scheduled reset is executed
            if (rebootPending)
            {
                return;
            }
            rebootPending = true;
            this.Log(LogLevel.Info, "Machine reboot scheduled");
            machine.LocalTimeSource.ExecuteInNearestSyncedState(_ =>
            {
                rebootPending = false;
                IsRebooting = true;
                // Before the reset, it changes the registers which select the level
                chipLevelReboot = ResetLevel?.IsChipLevel ?? false;
                try
                {
                    machine.Reset();
                }
                finally
                {
                    IsRebooting = false;
                }
            });
        }

        private LimitTimer timer;
        private readonly System.Collections.Generic.List<Action<ulong>> tickSubscribers = new System.Collections.Generic.List<Action<ulong>>();
        private IRPClocks clocks;
        private readonly RP2350Ticks ticks;
        private bool tickStopped;
        private bool enabled;
        private bool rebootPending;
        private bool chipLevelReboot;

        private IFlagRegisterField pauseJtag;
        private IFlagRegisterField pauseDbg0;
        private IFlagRegisterField pauseDbg1;
        private IFlagRegisterField tickEnable;

        private IValueRegisterField cycles;
        private bool forced;
        private bool rebootedByTimer;
        private uint[] scratch;

        private enum Registers
        {
            CTRL = 0x00,
            LOAD = 0x04,
            REASON = 0x08,
            SCRATCH0 = 0x0c,
            SCRATCH1 = 0x10,
            SCRATCH2 = 0x14,
            SCRATCH3 = 0x18,
            SCRATCH4 = 0x1c,
            SCRATCH5 = 0x20,
            SCRATCH6 = 0x24,
            SCRATCH7 = 0x28,
            TICK = 0x2c
        }
    }

}