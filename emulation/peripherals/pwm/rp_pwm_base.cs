/**
 * rp_pwm_base.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // PWM slices shared by RP2040 and RP2350: the five slice registers at
    // stride 0x14, the EN and INTR globals and one INTE/INTF/INTS group per
    // IRQ line. The chips differ in the number of slices (8 vs 12), the
    // global offsets and the number of IRQ groups, passed by the derived
    // classes. This step only stores the registers: no counter advance, no
    // pin drive and no IRQ line yet.
    public abstract class RpPwmBase : RP2040PeripheralBase
    {
        protected RpPwmBase(Machine machine, ulong address, int sliceCount, RpGpioBase gpio, IRPClocks clocks,
            long enOffset, long intrOffset, int interruptGroups) : base(machine, address)
        {
            this.sliceCount = sliceCount;
            this.gpio = gpio;
            this.clocks = clocks;
            this.enOffset = enOffset;
            this.intrOffset = intrOffset;
            this.sliceMask = (1u << sliceCount) - 1;
            csr = new uint[sliceCount];
            div = new uint[sliceCount];
            ctr = new uint[sliceCount];
            cc = new uint[sliceCount];
            top = new uint[sliceCount];
            inte = new uint[interruptGroups];
            intf = new uint[interruptGroups];
            DefineSliceRegisters();
            DefineEnAndIntr();
        }

        public override void Reset()
        {
            base.Reset();
            for (var i = 0; i < sliceCount; ++i)
            {
                csr[i] = 0;
                div[i] = 0x10;
                ctr[i] = 0;
                cc[i] = 0;
                top[i] = 0xffff;
            }
            intr = 0;
            for (var i = 0; i < inte.Length; ++i)
            {
                inte[i] = 0;
                intf[i] = 0;
            }
        }

        // INTR is write-one-to-clear. The XOR and CLEAR aliases clear a bit
        // when the write names it, the SET alias never does (base class).
        protected override uint WriteOneToClearMask(long offset)
        {
            return offset == intrOffset ? sliceMask : 0;
        }

        // IO registers ignore the width of a write: an 8- or 16-bit value is
        // replicated over all 32 bits (RP2040 2.1.4, RP2350 2.1.5).
        public override void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public override void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        protected void DefineInterruptGroup(int group, long inteOffset, long intfOffset, long intsOffset)
        {
            RegistersCollection.DefineRegister(inteOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => inte[group],
                    writeCallback: (_, value) => inte[group] = (uint)value, name: "PWM_IRQ" + group + "_INTE")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            RegistersCollection.DefineRegister(intfOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => intf[group],
                    writeCallback: (_, value) => intf[group] = (uint)value, name: "PWM_IRQ" + group + "_INTF")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            // INTS = (INTR & INTE) | INTF is an assumption, the datasheet
            // only says "interrupt status after masking & forcing" (Q1).
            RegistersCollection.DefineRegister(intsOffset)
                .WithValueField(0, sliceCount, FieldMode.Read,
                    valueProviderCallback: _ => (intr & inte[group]) | intf[group], name: "PWM_IRQ" + group + "_INTS")
                .WithReservedBits(sliceCount, 32 - sliceCount);
        }

        private void DefineSliceRegisters()
        {
            for (var k = 0; k < sliceCount; ++k)
            {
                var id = k;
                var first = k * 0x14;
                RegistersCollection.DefineRegister(first)
                    .WithFlag(0, valueProviderCallback: _ => GetBit(csr, id, 1),
                        writeCallback: (_, value) => SetBit(csr, id, 1, value), name: "PWM_CH" + id + "_CSR_EN")
                    .WithFlag(1, valueProviderCallback: _ => GetBit(csr, id, 2),
                        writeCallback: (_, value) => SetBit(csr, id, 2, value), name: "PWM_CH" + id + "_CSR_PH_CORRECT")
                    .WithFlag(2, valueProviderCallback: _ => GetBit(csr, id, 4),
                        writeCallback: (_, value) => SetBit(csr, id, 4, value), name: "PWM_CH" + id + "_CSR_A_INV")
                    .WithFlag(3, valueProviderCallback: _ => GetBit(csr, id, 8),
                        writeCallback: (_, value) => SetBit(csr, id, 8, value), name: "PWM_CH" + id + "_CSR_B_INV")
                    .WithValueField(4, 2, valueProviderCallback: _ => (csr[id] >> 4) & 3,
                        writeCallback: (_, value) => csr[id] = (csr[id] & ~0x30u) | ((uint)(value & 3) << 4),
                        name: "PWM_CH" + id + "_CSR_DIVMODE")
                    // PH_RET and PH_ADV are self-clearing pulses, they read 0;
                    // their effect on the counter comes with the counter.
                    .WithFlag(6, FieldMode.Read, valueProviderCallback: _ => false, name: "PWM_CH" + id + "_CSR_PH_RET")
                    .WithFlag(7, FieldMode.Read, valueProviderCallback: _ => false, name: "PWM_CH" + id + "_CSR_PH_ADV")
                    .WithReservedBits(8, 24);
                RegistersCollection.DefineRegister(first + 0x4)
                    .WithValueField(0, 4, valueProviderCallback: _ => div[id] & 0xf,
                        writeCallback: (_, value) => div[id] = (div[id] & ~0xfu) | (uint)value,
                        name: "PWM_CH" + id + "_DIV_FRAC")
                    .WithValueField(4, 8, valueProviderCallback: _ => (div[id] >> 4) & 0xff,
                        writeCallback: (_, value) => div[id] = (div[id] & 0xfu) | ((uint)value << 4),
                        name: "PWM_CH" + id + "_DIV_INT")
                    .WithReservedBits(12, 20);
                RegistersCollection.DefineRegister(first + 0x8)
                    .WithValueField(0, 16, valueProviderCallback: _ => ctr[id],
                        writeCallback: (_, value) => ctr[id] = (uint)value, name: "PWM_CH" + id + "_CTR")
                    .WithReservedBits(16, 16);
                RegistersCollection.DefineRegister(first + 0xc)
                    .WithValueField(0, 16, valueProviderCallback: _ => cc[id] & 0xffff,
                        writeCallback: (_, value) => cc[id] = (cc[id] & 0xffff0000u) | (uint)value,
                        name: "PWM_CH" + id + "_CC_A")
                    .WithValueField(16, 16, valueProviderCallback: _ => (cc[id] >> 16) & 0xffff,
                        writeCallback: (_, value) => cc[id] = (cc[id] & 0xffffu) | ((uint)value << 16),
                        name: "PWM_CH" + id + "_CC_B");
                RegistersCollection.DefineRegister(first + 0x10)
                    .WithValueField(0, 16, valueProviderCallback: _ => top[id],
                        writeCallback: (_, value) => top[id] = (uint)value, name: "PWM_CH" + id + "_TOP")
                    .WithReservedBits(16, 16);
            }
        }

        private void DefineEnAndIntr()
        {
            // EN aliases the EN bit of every CHk_CSR, both ways.
            RegistersCollection.DefineRegister(enOffset)
                .WithValueField(0, sliceCount,
                    valueProviderCallback: _ =>
                    {
                        uint mask = 0;
                        for (var i = 0; i < sliceCount; ++i)
                        {
                            if ((csr[i] & 1) != 0)
                            {
                                mask |= 1u << i;
                            }
                        }
                        return mask;
                    },
                    writeCallback: (_, value) =>
                    {
                        for (var i = 0; i < sliceCount; ++i)
                        {
                            SetBit(csr, i, 1, ((uint)value >> i & 1) != 0);
                        }
                    }, name: "PWM_EN")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            RegistersCollection.DefineRegister(intrOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => intr,
                    // Writing a 1 clears the flag, writing 0 keeps it.
                    writeCallback: (_, value) => intr &= ~((uint)value & sliceMask), name: "PWM_INTR")
                .WithReservedBits(sliceCount, 32 - sliceCount);
        }

        private static bool GetBit(uint[] values, int index, uint mask)
        {
            return (values[index] & mask) != 0;
        }

        private static void SetBit(uint[] values, int index, uint mask, bool value)
        {
            values[index] = value ? values[index] | mask : values[index] & ~mask;
        }

        protected readonly int sliceCount;
        protected readonly uint sliceMask;
        protected readonly RpGpioBase gpio;
        protected readonly IRPClocks clocks;
        private readonly long enOffset;
        private readonly long intrOffset;
        private readonly uint[] csr;
        private readonly uint[] div;
        private readonly uint[] ctr;
        private readonly uint[] cc;
        private readonly uint[] top;
        private uint intr;
        private readonly uint[] inte;
        private readonly uint[] intf;
    }
}
