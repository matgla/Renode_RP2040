/**
 * rp_nvic_base.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.IRQControllers
{
    // NVIC of Renode with the number of lines and the priority bits of the chip, and with the NMI that both chips make from the
    // interrupt lines. Measured on RP2350 with tests/hardware/irq_questions (Q1-Q6), RP2040 follows its datasheet (2.3.2).
    //
    // - Bits of lines that do not exist read 0 and can not be written. The spare lines exist, software can set them pending.
    // - NMI: the lines selected by NmiMask are ORed. It is a level, the handler is entered again until it drops. It follows the
    //   lines only, so an interrupt set pending by software does not raise it, and ISER and PRIMASK do not matter.
    // - A line that stays high over a reset of the core is pending after it.
    public abstract class RpNvicBase : NVIC, IDoubleWordPeripheral, IGPIOReceiver
    {
        protected RpNvicBase(IMachine machine, ulong systickFrequency, byte priorityMask, bool haltSystickOnDeepSleep, int numberOfInterrupts)
            : base(machine, systickFrequency, priorityMask, haltSystickOnDeepSleep)
        {
            this.priorityMask = priorityMask * 0x01010101u;
            this.numberOfInterrupts = numberOfInterrupts;
        }

        // The methods of the base class are not virtual, the bus and the lines get here through the interfaces
        public new void OnGPIO(int number, bool value)
        {
            lock (lineLock)
            {
                lines = value ? lines | 1ul << number : lines & ~(1ul << number);
            }
            base.OnGPIO(number, value);
            UpdateNmi();
        }

        public new void WriteDoubleWord(long offset, uint value)
        {
            if (offset == SoftwareTriggerInterrupt && value >= numberOfInterrupts)
            {
                return;
            }
            base.WriteDoubleWord(offset, WithoutMissingBits(offset, value));
        }

        public new void WriteDoubleWord(long offset, uint value, bool isSecure)
        {
            if (offset == SoftwareTriggerInterrupt && value >= numberOfInterrupts)
            {
                return;
            }
            base.WriteDoubleWord(offset, WithoutMissingBits(offset, value), isSecure);
        }

        public new uint ReadDoubleWord(long offset)
        {
            return offset == InterruptControllerType ? LinesNumber : base.ReadDoubleWord(offset);
        }

        public new uint ReadDoubleWord(long offset, bool isSecure)
        {
            return offset == InterruptControllerType ? LinesNumber : base.ReadDoubleWord(offset, isSecure);
        }

        // Reset of the machine. The blocks drop their lines themselves, maybe after this reset
        public new void Reset()
        {
            base.Reset();
            lock (lineLock)
            {
                nmi = false;
            }
            CoreReset?.Invoke();
        }

        // Reset of this core only, all blocks keep working. The machine has to be in a synced state
        public void ResetWithCore()
        {
            Reset();
            for (var i = 0; i < numberOfInterrupts; ++i)
            {
                if ((lines & 1ul << i) != 0)
                {
                    base.OnGPIO(i, true);
                }
            }
            UpdateNmi();
        }

        // The register belongs to another block, which also resets it
        public ulong NmiMask
        {
            get => nmiMask;
            set
            {
                lock (lineLock)
                {
                    nmiMask = value;
                }
                UpdateNmi();
            }
        }

        // For core-local registers outside of the NVIC
        public event Action CoreReset;

        protected uint WithoutMissingBits(long offset, uint value)
        {
            if (offset >= SetEnable && offset < ActiveBit || offset >= TargetNonSecure && offset < TargetNonSecureEnd)
            {
                // 32 lines in a word, each bank of registers has 0x80 bytes
                var missing = (int)(offset % 0x80) * 8 + 32 - numberOfInterrupts;
                return missing <= 0 ? value : missing >= 32 ? 0 : value & uint.MaxValue >> missing;
            }
            if (offset >= Priority && offset < PriorityEnd)
            {
                // 4 lines in a word
                var missing = (int)(offset - Priority) + 4 - numberOfInterrupts;
                return missing <= 0 ? value & priorityMask : missing >= 4 ? 0 : value & priorityMask & uint.MaxValue >> 8 * missing;
            }
            if (offset >= SystemHandlerPriority1 && offset <= SystemHandlerPriority3)
            {
                return value & priorityMask;
            }
            return value;
        }

        // Lines change on the threads of both cores and of the clocks. Only one thread changes the NMI at a time, and it looks again
        // for changes made in the meantime, so the last level wins
        private void UpdateNmi()
        {
            while (true)
            {
                bool level;
                lock (lineLock)
                {
                    level = (lines & nmiMask) != 0;
                    if (nmiChanging || level == nmi)
                    {
                        return;
                    }
                    nmi = level;
                    nmiChanging = true;
                }
                // OnGPIO of Renode adds 16 to the number of the line, the exception of the NMI is 2. It keeps the level, so the
                // exception is pending again after its handler
                base.OnGPIO(NmiException - FirstInterrupt, level);
                lock (lineLock)
                {
                    nmiChanging = false;
                }
            }
        }

        // INTLINESNUM: groups of 32 lines, without the first one
        private uint LinesNumber => (uint)(numberOfInterrupts - 1) / 32;

        private ulong lines;
        private ulong nmiMask;
        private bool nmi;
        private bool nmiChanging;

        // Never taken while the NVIC of Renode is called: it can enable the SysTick, which needs the lock of the clock source, and
        // timers change lines with that lock taken
        private readonly object lineLock = new object();
        private readonly uint priorityMask;
        private readonly int numberOfInterrupts;

        private const int NmiException = 2;
        private const int FirstInterrupt = 16;

        private const long InterruptControllerType = 0x4;
        private const long SetEnable = 0x100;
        private const long ActiveBit = 0x300;
        private const long TargetNonSecure = 0x380;
        private const long TargetNonSecureEnd = 0x3c0;
        private const long Priority = 0x400;
        private const long PriorityEnd = 0x7f0;
        private const long SystemHandlerPriority1 = 0xd18;
        private const long SystemHandlerPriority3 = 0xd20;
        private const long SoftwareTriggerInterrupt = 0xf00;
    }
}
