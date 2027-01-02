/**
 * rp_watchdog_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Migrant;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Time;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Logging;
using System.Linq;
using System;

namespace Antmicro.Renode.Peripherals.Timers
{

    // Tells whether a reboot by the watchdog is a reset of chip level
    public interface IWatchdogResetLevel
    {
        bool IsChipLevel { get; }
        bool HasResetLevel { get; }
    }

    // Whether PSM WDSEL selects at least one stage
    public interface IWatchdogResetSelection
    {
        bool HasResetSelection { get; }
    }

    // RESETS: single blocks are reset when WDSEL of the PSM selects nothing, the program runs on
    public interface IWatchdogBlockReset
    {
        bool HasBlockSelection { get; }
        void ResetSelectedBlocks(bool tickRunning);
        void OnTickRunning();
    }

    // The watchdog is shared by RP2040 and RP2350. RP2040 has its own tick generator
    // (TICK register); RP2350 gets the tick from the TICKS block.
    public abstract class RpWatchdogBase : RP2040PeripheralBase
    {
        protected RpWatchdogBase(Machine machine, ulong address, IRPClocks clocks, RP2350Ticks ticks, bool hasTickRegister, bool loadSetClearFault) : base(machine, address)
        {
            // tick is 1us always according to datasheet
            // but due to errata ticks are incremented twice instead of once, so easiest way
            // is to just multiply frequency by two
            timer = new LimitTimer(machine.ClockSource, 2000000, this, "WATCHDOG", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            timer.LimitReached += TimeoutReboot;
            debugTimer = new LimitTimer(machine.ClockSource, 10000, this, "WATCHDOG_DEBUG", direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            debugTimer.LimitReached += DebugPoll;
            this.clocks = clocks;
            scratch = new uint[8];
            forced = false;
            rebootedByTimer = false;
            this.ticks = ticks;
            this.hasTickRegister = hasTickRegister;
            // Q2 was measured only on RP2350. RP2040 keeps the documented
            // default of counting from zero when ENABLE is written first.
            requireLoadForEnable = hasTickRegister == false;
            this.loadSetClearFault = loadSetClearFault;
            DefineRegisters();
            Reset();
            if (hasTickRegister)
            {
                clocks.OnRefClockChange(_ => UpdateTimerFrequency());
            }
            else if (ticks != null)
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
            debugTimer.Enabled = false;
            debugTimer.Value = 0;
            enabled = false;
            loadWritten = false;
            expired = false;
            debugPaused = false;
            pausedTimerValue = 0;
            pauseJtag.Value = true;
            pauseDbg0.Value = true;
            pauseDbg1.Value = true;
            HookCpus();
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

        // Set by PSM on both chips. A null value means that PSM is not present;
        // in that case the historical whole-machine reset is preserved.
        public IWatchdogResetSelection ResetSelection { get; set; }

        // Set by RESETS on both chips
        public IWatchdogBlockReset BlockReset { get; set; }

        // Tick output for the system timer (RP2040): clk_ref / CYCLES while
        // the tick generator is enabled, 0 otherwise. One tick per count;
        // the RP2040-E1 doubling applies only to the watchdog counter.
        public ulong TickFrequency => hasTickRegister && tickEnable.Value && cycles.Value != 0
            ? clocks.ReferenceClockFrequency / cycles.Value : 0;

        public void OnTickChange(Action<ulong> action)
        {
            tickSubscribers.Add(action);
        }

        private void NotifyTick()
        {
            if (!hasTickRegister)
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
            // ENABLE without a LOAD write does not start a countdown (Q2).
            // A debug pause has its own timer, so the visible counter stays frozen.
            if (!tickStopped)
            {
                BlockReset?.OnTickRunning();
            }
            timer.Enabled = enabled && (!requireLoadForEnable || loadWritten) && !expired && !tickStopped && !debugPaused;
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
                        UpdateDebugPause();
                        return debugPaused ? pausedTimerValue : timer.Value;
                    }, name: "TIME")
                .WithFlag(24, out pauseJtag, name: "PAUSE_JTAG")
                .WithFlag(25, out pauseDbg0, name: "PAUSE_DBG0")
                .WithFlag(26, out pauseDbg1, name: "PAUSE_DBG1")
                .WithReservedBits(27, 3)
                .WithFlag(30, FieldMode.Read | FieldMode.Write, valueProviderCallback: _ => enabled, name: "ENABLED")
                .WithFlag(31, FieldMode.Write, name: "TRIGGER")
                .WithWriteCallback((_, value) => OnControlWrite((value & (1u << 30)) != 0, (value & (1u << 31)) != 0));
            // Q1/Q3: LOAD is write-only. A read returns zero; the write still
            // loads CTRL.TIME, including while the watchdog is disabled.
            Registers.LOAD.Define(this)
                .WithValueField(0, 24, FieldMode.Write,
                    writeCallback: (_, value) => OnLoadWrite(value), name: "LOAD")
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

            if (!hasTickRegister)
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

        private void OnControlWrite(bool enable, bool trigger)
        {
            if (enable && !enabled)
            {
                expired = false;
            }
            enabled = enable;
            this.Log(LogLevel.Debug, "Watchdog enable: {0}", enable);
            HookCpus();
            // The PAUSE bits could change, too
            UpdateDebugPause();
            UpdateTimerEnabled();
            if (trigger)
            {
                RequestReboot(rebootByTimer: false);
            }
        }

        private void OnLoadWrite(ulong value)
        {
            loadWritten = true;
            expired = false;
            if (debugPaused)
            {
                pausedTimerValue = value;
            }
            else
            {
                timer.Value = value;
            }
            UpdateTimerEnabled();
        }

        // CPUs are created after the watchdog, so they are not known in the constructor
        private void HookCpus()
        {
            if (cpusHooked)
            {
                return;
            }
            foreach (var cpu in machine.SystemBus.GetCPUs().OfType<ICpuSupportingGdb>())
            {
                cpu.Halted += OnCpuHalted;
                cpusHooked = true;
            }
        }

        // Called from the thread of the CPU or of the debugger
        private void OnCpuHalted(HaltArguments _)
        {
            machine.LocalTimeSource.ExecuteInNearestSyncedState(__ => UpdateDebugPause());
        }

        // A core stopped by GDB is in the SingleStep mode, HaltedByDebugger stays false then. The time
        // of the machine only runs on with "emulation SingleStepBlocking false", otherwise
        // the whole machine waits, and the counter with it.
        private static bool IsInDebugState(ICpuSupportingGdb cpu)
        {
            return cpu.DebuggerConnected && (cpu.HaltedByDebugger || cpu.ExecutionMode == ExecutionMode.SingleStep);
        }

        private bool DebugPauseActive()
        {
            return IsCoreStoppedByDebugger(machine, pauseDbg0.Value, pauseDbg1.Value);
        }

        // Used by the timers, too: their DBGPAUSE has the same bits
        public static bool IsCoreStoppedByDebugger(IMachine machine, bool core0, bool core1)
        {
            foreach (var cpu in machine.SystemBus.GetCPUs().OfType<ICpuSupportingGdb>())
            {
                if (!IsInDebugState(cpu))
                {
                    continue;
                }
                var slot = machine.SystemBus.GetCPUSlot(cpu);
                if ((slot == 0 && core0) || (slot == 1 && core1))
                {
                    return true;
                }
            }
            return false;
        }

        private void PauseForDebugger(ulong remaining)
        {
            pausedTimerValue = remaining;
            debugPaused = true;
            timer.Enabled = false;
            StartDebugPoll();
        }

        private void UpdateDebugPause()
        {
            var active = enabled && DebugPauseActive();
            if (active && !debugPaused)
            {
                PauseForDebugger(timer.Value);
            }
            else if (!active && debugPaused)
            {
                debugPaused = false;
                timer.Value = pausedTimerValue;
                UpdateTimerEnabled();
            }
        }

        // There is no event when a core runs on, so this is checked every 100 us.
        // The separate timer does not change TIME.
        private void StartDebugPoll()
        {
            debugTimer.Value = 1;
            debugTimer.Enabled = true;
        }

        private void DebugPoll()
        {
            debugTimer.Enabled = false;
            UpdateDebugPause();
            if (debugPaused)
            {
                StartDebugPoll();
            }
        }

        private void TimeoutReboot()
        {
            // Limit events queued before a reset or a disabled watchdog are stale.
            if (!enabled || (requireLoadForEnable && !loadWritten) || expired || debugPaused)
            {
                return;
            }
            if (DebugPauseActive())
            {
                // The core stopped in this quantum, before the pause could start.
                // One count is left for the time after the debugger.
                PauseForDebugger(1);
                return;
            }
            this.Log(LogLevel.Info, "Watchdog fired!");
            RequestReboot(rebootByTimer: true);
        }

        // PAUSE_DBGn stops only the counter, TRIGGER reboots at once (Q5b)
        private void RequestReboot(bool rebootByTimer)
        {
            if (rebootPending)
            {
                return;
            }
            if (NoResetSelection())
            {
                CompleteWithoutReset(rebootByTimer);
                return;
            }

            // RP2350 hardware stays in the selected reset stages without its
            // tick. Renode cannot represent that state, so halt the cores (D5).
            if (!hasTickRegister && tickStopped)
            {
                this.Log(LogLevel.Warning, "Watchdog reset requested without TICKS.WATCHDOG tick; halting both cores");
                foreach (var cpu in machine.SystemBus.GetCPUs().OfType<CortexM>())
                {
                    cpu.IsHalted = true;
                }
                return;
            }

            expired = rebootByTimer;
            forced = !rebootByTimer;
            rebootedByTimer = rebootByTimer;
            if (rebootByTimer)
            {
                // A real chip reset clears ENABLE; this also prevents a queued
                // limit event from firing again before the reset is executed.
                enabled = false;
            }
            Reboot();
        }

        private bool NoResetSelection()
        {
            if (ResetSelection == null || ResetSelection.HasResetSelection)
            {
                return false;
            }
            if (ResetLevel != null && ResetLevel.HasResetLevel)
            {
                // PSM selects nothing, but POWMAN still requests a watchdog
                // reboot. IsChipLevel remains false if PSM does not select
                // CLOCKS, so the reset has no POWMAN side effects.
                return false;
            }
            this.Log(LogLevel.Info, "PSM WDSEL is 0, {0}", BlockReset != null && BlockReset.HasBlockSelection
                ? "only the blocks selected in WDSEL of RESETS are reset" : "nothing is reset");
            return true;
        }

        // Q4, Q4b: ENABLE stays as written, TIME is zero and no timeout follows.
        // Q4c: without the tick TIME does not change.
        private void CompleteWithoutReset(bool rebootByTimer)
        {
            forced = !rebootByTimer;
            rebootedByTimer = rebootByTimer;
            BlockReset?.ResetSelectedBlocks(tickRunning: !tickStopped);
            if (tickStopped)
            {
                return;
            }
            expired = true;
            UpdateTimerEnabled();
            timer.Value = 0;
            pausedTimerValue = 0;
        }

        private void Reboot()
        {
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

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (loadSetClearFault && offset == (long)Registers.LOAD)
            {
                // Measured on RP2350B with a previous LOAD value (Q1).
                throw new BusAccessException(BusAccessError.GenericError);
            }
            base.WriteDoubleWordSet(offset, value);
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (loadSetClearFault && offset == (long)Registers.LOAD)
            {
                throw new BusAccessException(BusAccessError.GenericError);
            }
            base.WriteDoubleWordClear(offset, value);
        }

        private LimitTimer timer;
        private readonly LimitTimer debugTimer;
        private readonly System.Collections.Generic.List<Action<ulong>> tickSubscribers = new System.Collections.Generic.List<Action<ulong>>();
        private IRPClocks clocks;
        private readonly RP2350Ticks ticks;
        private readonly bool hasTickRegister;
        private readonly bool requireLoadForEnable;
        private readonly bool loadSetClearFault;
        private bool tickStopped;
        private bool enabled;
        private bool loadWritten;
        private bool expired;
        private bool debugPaused;
        // Events are not in a snapshot
        [Transient]
        private bool cpusHooked;
        private ulong pausedTimerValue;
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