/**
 * rp2350_bootram_registers.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Registers placed after the 1 kB bootram (BOOTRAM_BASE + 0x800): write-once bits
    // and boot locks, which work like SIO spinlocks and are used by bootrom and SDK.
    public class RP2350BootRamRegisters : BasicDoubleWordPeripheral, IKnownSize
    {
        public RP2350BootRamRegisters(IMachine machine) : base(machine)
        {
            // bits can only be set, reset clears them
            Registers.WriteOnce0.Define(this)
                .WithValueField(0, 32, writeCallback: (_, value) => writeOnce0 |= (uint)value, valueProviderCallback: _ => writeOnce0, name: "WRITE_ONCE0");
            Registers.WriteOnce1.Define(this)
                .WithValueField(0, 32, writeCallback: (_, value) => writeOnce1 |= (uint)value, valueProviderCallback: _ => writeOnce1, name: "WRITE_ONCE1");
            // bit set means the lock is free
            Registers.BootlockStat.Define(this, AllLocksFree)
                .WithValueField(0, NumberOfLocks, out lockStatus, name: "BOOTLOCK_STAT")
                .WithReservedBits(NumberOfLocks, 32 - NumberOfLocks);

            for (var i = 0; i < NumberOfLocks; ++i)
            {
                var id = i;
                RegistersCollection.DefineRegister((long)Registers.Bootlock0 + 4 * id)
                    .WithValueField(0, 32,
                        valueProviderCallback: _ =>
                        {
                            lock (lockStatus)
                            {
                                var mask = 1ul << id;
                                if ((lockStatus.Value & mask) == 0)
                                {
                                    return 0;
                                }
                                lockStatus.Value &= ~mask;
                                return mask;
                            }
                        },
                        writeCallback: (_, __) =>
                        {
                            lock (lockStatus)
                            {
                                lockStatus.Value |= 1ul << id;
                            }
                        },
                        name: "BOOTLOCK" + id);
            }
        }

        public override void Reset()
        {
            base.Reset();
            writeOnce0 = 0;
            writeOnce1 = 0;
        }

        public long Size => 0x100;

        private uint writeOnce0;
        private uint writeOnce1;
        private IValueRegisterField lockStatus;

        private const int NumberOfLocks = 8;
        private const uint AllLocksFree = 0xff;

        private enum Registers
        {
            WriteOnce0 = 0x00,
            WriteOnce1 = 0x04,
            BootlockStat = 0x08,
            Bootlock0 = 0x0c,
        }
    }
}
