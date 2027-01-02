/**
 * rp_resets_base.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Reset controller shared by RP2040 and RP2350, a chip gives only its table of blocks. Measured on RP2350 with
    // tests/hardware/resets_questions, RP2040 is assumed to be the same.
    //
    // A block is reset when its bit of RESET goes from 0 to 1. Until it is released nothing reaches its registers: reads
    // give 0 and writes are lost, Renode logs an access to a locked peripheral. The pads are an exception, see RpPadsBase. Bits without a model only work in the
    // registers.
    public abstract class RpResetsBase : RP2040PeripheralBase, IWatchdogBlockReset
    {
        protected RpResetsBase(IMachine machine, ulong address, int numberOfBlocks, int alwaysDoneBit, RpWatchdogBase watchdog) : base(machine, address)
        {
            validBits = (uint)((1ul << numberOfBlocks) - 1);
            alwaysDone = 1u << alwaysDoneBit;
            DefineRegisters();
            if (watchdog != null)
            {
                watchdog.BlockReset = this;
            }
        }

        // The models are reset by the machine, too
        public override void Reset()
        {
            base.Reset();
            lock (sync)
            {
                reset = validBits;
                wdsel = 0;
                held = 0;
                waitingForClock = 0;
            }
            UpdateAccess(validBits);
        }

        // For scripts that use peripherals without firmware
        public void ReleaseAll()
        {
            lock (sync)
            {
                reset = 0;
                held = 0;
                waitingForClock = 0;
            }
            UpdateAccess(validBits);
        }

        public bool HasBlockSelection => wdsel != 0;

        // Without its tick the watchdog can not end the reset, the blocks stay in it until the tick runs
        public void ResetSelectedBlocks(bool tickRunning)
        {
            uint selected;
            lock (sync)
            {
                selected = wdsel;
                // A block that software holds in reset is already in it
                held |= selected;
                BeginChange(selected);
            }
            ResetBlocks(selected);
            EndChange(selected);
            if (tickRunning)
            {
                OnTickRunning();
            }
        }

        public void OnTickRunning()
        {
            if (held == 0)
            {
                return;
            }
            uint released;
            lock (sync)
            {
                released = held;
                held = 0;
                WaitForClocks(released & ~reset);
                BeginChange(released);
            }
            UpdateAccess(released);
            EndChange(released);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            Write(offset, _ => value);
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            Write(offset, current => current ^ value);
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            Write(offset, current => current | value);
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            Write(offset, current => current & ~value);
        }

        // A narrow value is replicated over all 32 bits
        public override void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public override void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        // Blocks are reset in the order of these calls: the DMA first, so that it does not write to a clean block,
        // the pins last. The clock is the one that DONE waits for.
        protected void AddBlock(int bit, IPeripheral peripheral, Func<ulong> clock = null)
        {
            if (peripheral != null || clock != null)
            {
                blocks.Add(new Block { Bit = 1u << bit, Peripheral = peripheral, Clock = clock });
            }
        }

        protected void OnClockChange()
        {
            lock (sync)
            {
                var released = waitingForClock;
                waitingForClock = 0;
                WaitForClocks(released);
            }
        }

        private void DefineRegisters()
        {
            Registers.RESET.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => reset, name: "RESET");
            Registers.WDSEL.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => wdsel, name: "WDSEL");
            Registers.DONE.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => GetDone(), name: "RESET_DONE");
        }

        // With the lock, because a write changes these fields one after another
        private uint GetDone()
        {
            lock (sync)
            {
                return (validBits & ~(reset | held | waitingForClock | changing)) | alwaysDone;
            }
        }

        // Both cores use the aliases at the same time, so a register is read and written with the lock. The models are
        // called without it, they take their own locks and call each other.
        private void Write(long offset, Func<uint, uint> change)
        {
            uint asserted = 0;
            uint released = 0;
            lock (sync)
            {
                switch ((Registers)offset)
                {
                    case Registers.RESET:
                        var previous = reset;
                        reset = change(previous) & validBits;
                        asserted = reset & ~previous;
                        released = previous & ~reset;
                        waitingForClock &= ~asserted;
                        WaitForClocks(released & ~held);
                        BeginChange(asserted | released);
                        break;
                    case Registers.WDSEL:
                        wdsel = change(wdsel) & validBits;
                        return;
                    case Registers.DONE:
                        return; // Read only
                    default:
                        this.Log(LogLevel.Warning, "Write to an unknown register 0x{0:X}", offset);
                        return;
                }
            }
            ResetBlocks(asserted);
            UpdateAccess(released);
            EndChange(asserted | released);
        }

        // The models are changed without the lock. Until this ends DONE is 0, otherwise the other core could use a block that
        // can not be reached yet, or that is still being reset. Has to be called with the lock
        private void BeginChange(uint mask)
        {
            for (int bit = 0; bit < changes.Length; ++bit)
            {
                changes[bit] += (int)(mask >> bit & 1);
            }
            changing |= mask;
        }

        private void EndChange(uint mask)
        {
            lock (sync)
            {
                uint ended = 0;
                for (int bit = 0; bit < changes.Length; ++bit)
                {
                    if ((mask >> bit & 1) != 0 && --changes[bit] == 0)
                    {
                        ended |= 1u << bit;
                    }
                }
                changing &= ~ended;
            }
        }

        private void WaitForClocks(uint mask)
        {
            foreach (var block in blocks)
            {
                if ((block.Bit & mask) != 0 && block.Clock != null && block.Clock() == 0)
                {
                    waitingForClock |= block.Bit;
                }
            }
        }

        private void ResetBlocks(uint mask)
        {
            if (mask == 0)
            {
                return;
            }
            // All of them first, a DMA that still runs must not write to a block that is clean
            UpdateAccess(mask);
            foreach (var block in blocks)
            {
                if ((block.Bit & mask) == 0 || block.Peripheral == null)
                {
                    continue;
                }
                this.Log(LogLevel.Debug, "Resetting {0}", block.Peripheral.GetName());
                if (block.Peripheral is IBlockResettable resettable)
                {
                    resettable.ResetBlock();
                }
                else
                {
                    block.Peripheral.Reset();
                }
            }
        }

        private void UpdateAccess(uint mask)
        {
            lock (accessSync)
            {
                var blocked = reset | held;
                foreach (var block in blocks)
                {
                    if ((block.Bit & mask) == 0 || block.Peripheral == null)
                    {
                        continue;
                    }
                    if (block.Peripheral is IInformedOfReset informed)
                    {
                        informed.InReset = (block.Bit & blocked) != 0;
                    }
                    if (!(block.Peripheral is IAccessibleInReset))
                    {
                        sysbus.SetPeripheralEnabled(block.Peripheral, (block.Bit & blocked) == 0);
                    }
                }
            }
        }

        private volatile uint reset;
        private volatile uint wdsel;
        // Reset by the watchdog, which has no tick
        private volatile uint held;
        private volatile uint waitingForClock;
        // Blocks that a write is resetting or releasing right now, and the number of such writes for each of them
        private volatile uint changing;
        private readonly int[] changes = new int[32];

        private readonly uint validBits;
        private readonly uint alwaysDone;
        private readonly List<Block> blocks = new List<Block>();
        private readonly object sync = new object();
        private readonly object accessSync = new object();

        private class Block
        {
            public uint Bit;
            public IPeripheral Peripheral;
            public Func<ulong> Clock;
        }

        private enum Registers
        {
            RESET = 0x0,
            WDSEL = 0x4,
            DONE = 0x8
        }
    }
}
