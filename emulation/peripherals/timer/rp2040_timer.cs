using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using System;
using Antmicro.Renode.Time;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Timers
{

    public class Alarm
    {
        public bool IrqEnabled { get; set; }
        public GPIO Irq { get; set; }

        public bool Fired { get; set; }
        public bool Enabled { get; private set; }
        public bool TickRunning => timer.TickRunning;
        private readonly RP2040Timer timer;
        public LimitTimer Clock { get; private set; }

        public Alarm(RP2040Timer timer, IMachine machine, int id)
        {
            this.timer = timer;
            Irq = new GPIO();
            IrqEnabled = false;

            Clock = new LimitTimer(machine.ClockSource, 1000000, timer, "AlarmTimer" + id, direction: Direction.Ascending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true)
            {
                AutoUpdate = true,
                Value = 0
            };
            Clock.LimitReached += OnCounterFired;
        }

        public void Reset()
        {
            Irq.Unset();
            IrqEnabled = false;
            Enabled = false;
            Clock.Enabled = false;
            Clock.Value = 0;
            Clock.Limit = 0;
        }

        public void Enable(bool value)
        {
            Enabled = value;
            Clock.Enabled = value && TickRunning;
        }
        public void SetAlarm(ulong currentTicks, ulong limit)
        {
            Fired = false;
            Clock.Limit = limit;
            Clock.Value = currentTicks;
        }

        private void OnCounterFired()
        {
            // disarmed, a later change of the tick must not start it again
            Enabled = false;
            if (IrqEnabled)
            {
                Fired = true;
                Clock.Enabled = false;
                Irq.Set(true);
            }
        }
    }
    public class RP2040Timer : RP2040PeripheralBase, IKnownSize
    {
        private enum Registers
        {
            ALARM0 = 0x10,
            ALARM1 = 0x14,
            ALARM2 = 0x18,
            ALARM3 = 0x1c,
            ARMED = 0x20,
            TIMERAWH = 0x24,
            TIMERAWL = 0x28,
        }

        private enum InterruptRegisters
        {
            INTR = 0x0,
            INTE = 0x4,
            INTF = 0x8,
            INTS = 0xc
        }

        Alarm[] alarms;
        // RP2350 has LOCKED and SOURCE registers before interrupt registers, which starts at 0x3c
        // Without a tick source the timer counts at 1 MHz as before. With one
        // (the watchdog tick generator on RP2040, TICKS Timer0/Timer1 on
        // RP2350) it counts one tick per count and stops at frequency 0.
        public RP2040Timer(Machine machine, ulong address, long interruptRegistersOffset = 0x34, RP2040Watchdog watchdog = null, RP2350Ticks ticks = null, int tickGenerator = 2) : base(machine, address)
        {
            this.interruptRegistersOffset = interruptRegistersOffset;
            IRQs = new GPIO[4];
            for (int i = 0; i < 4; ++i)
            {
                IRQs[i] = new GPIO();
            }
            alarms = new Alarm[4];
            for (int i = 0; i < alarms.Length; ++i)
            {
                alarms[i] = new Alarm(this, machine, i)
                {
                    Irq = IRQs[i]
                };
            }

            Clock = new LimitTimer(machine.ClockSource, 1000000, this, "SystemClock", limit: 0xffffffffffffffff, direction: Direction.Ascending, eventEnabled: false, enabled: true, workMode: WorkMode.Periodic);
            if (watchdog != null)
            {
                tickSource = () => watchdog.TickFrequency;
                watchdog.OnTickChange(UpdateTickFrequency);
            }
            else if (ticks != null)
            {
                var generator = (RP2350Ticks.Generator)tickGenerator;
                tickSource = () => ticks.TickFrequency(generator);
                ticks.OnTickChange(generator, UpdateTickFrequency);
            }
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            for (int i = 0; i < IRQs.Length; ++i)
            {
                IRQs[i].Unset();
            }
            for (int i = 0; i < alarms.Length; ++i)
            {
                alarms[i].Reset();
            }
            Clock.Value = 0;
            // the tick generator is another block, it may still run
            UpdateTickFrequency(tickSource());
        }

        private void UpdateTickFrequency(ulong frequency)
        {
            tickFrequency = frequency;
            if (frequency == 0)
            {
                Clock.Enabled = false;
                foreach (var alarm in alarms)
                {
                    alarm.Clock.Enabled = false;
                }
                return;
            }
            Clock.Frequency = frequency;
            Clock.Enabled = true;
            foreach (var alarm in alarms)
            {
                alarm.Clock.Frequency = frequency;
                alarm.Clock.Enabled = alarm.Enabled;
            }
        }

        public bool TickRunning => tickFrequency != 0;
        private ulong tickFrequency = 1000000;
        private readonly Func<ulong> tickSource = () => 1000000;
        public void DefineRegisters()
        {
            Registers.TIMERAWH.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => (Clock.Value >> 32) & 0xffffffff,
                    name: "TIMERAWH");
            Registers.TIMERAWL.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => Clock.Value & 0xffffffff,
                    name: "TIMERAWL");

            DefineInterruptRegister(InterruptRegisters.INTR)
                .WithFlags(0, 4, FieldMode.Write,
                    writeCallback: (i, _, value) =>
                    {
                        alarms[i].Irq.Unset();
                    },
                    name: "INTR");

            Registers.ARMED.Define(this)
                .WithFlags(0, 4, FieldMode.Write,
                    writeCallback: (i, _, value) => alarms[i].Enable(!value),
                    name: "ARMED");

            DefineInterruptRegister(InterruptRegisters.INTS)
                .WithFlags(0, 4, FieldMode.Read,
                    valueProviderCallback: (i, _) => alarms[i].IrqEnabled,
                    name: "INTS");

            DefineInterruptRegister(InterruptRegisters.INTE)
                .WithFlags(0, 4, FieldMode.Write | FieldMode.Read,
                    writeCallback: (i, _, value) => alarms[i].IrqEnabled = true,
                    name: "INTE");

            DefineInterruptRegister(InterruptRegisters.INTF)
                .WithFlags(0, 4, FieldMode.Write | FieldMode.Read,
                    writeCallback: (i, _, value) => alarms[i].Irq.Set(value),
                    name: "INTF");

            int alarmNumber = 0;
            foreach (Registers r in Enum.GetValues(typeof(Registers)))
            {
                if (r >= Registers.ALARM0 && r <= Registers.ALARM3)
                {
                    int id = alarmNumber;
                    r.Define(this)
                        .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                            writeCallback: (_, val) =>
                            {
                                alarms[id].SetAlarm(Clock.Value, val);
                                alarms[id].Enable(true);
                            },
                            valueProviderCallback: _ => alarms[id].Clock.Value,
                            name: "ALARM" + id);
                    alarmNumber++;
                }
            }
        }
        private DoubleWordRegister DefineInterruptRegister(InterruptRegisters register)
        {
            return RegistersCollection.DefineRegister(interruptRegistersOffset + (long)register);
        }

        public GPIO[] IRQs { get; private set; }
        public GPIO IRQ0 => IRQs[0];
        public GPIO IRQ1 => IRQs[1];
        public GPIO IRQ2 => IRQs[2];
        public GPIO IRQ3 => IRQs[3];

        private LimitTimer Clock;
        private readonly long interruptRegistersOffset;
    }
}
