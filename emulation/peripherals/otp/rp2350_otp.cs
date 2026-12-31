/**
 * rp2350_otp.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Registers of the OTP controller of RP2350. Only the software locks work, for a blank OTP
    // (no page is locked after a reset). They do not restrict anything. All other registers
    // read 0, OTP data is not modelled.
    //
    // The bootrom sets the lock of each page before it enters BOOTSEL and reads it back.
    public class RP2350OTP : RP2040PeripheralBase
    {
        public RP2350OTP(IMachine machine, ulong address) : base(machine, address)
        {
            DefineRegisters();
            Reset();
        }

        private void DefineRegisters()
        {
            for (var page = 0; page < NumberOfPages; ++page)
            {
                IValueRegisterField locks = null;
                // Bits 1:0 SEC, 3:2 NSEC. A lock can only advance: a write is ORed with the value
                RegistersCollection.DefineRegister(SwLock0 + 4 * page)
                    .WithValueField(0, 4, out locks,
                        writeCallback: (previous, value) => locks.Value = previous | value, name: "SW_LOCK")
                    // The bootrom writes the value to all bytes, the upper ones read 0
                    .WithValueField(4, 28, valueProviderCallback: _ => 0, name: "RESERVED");
            }

            for (var offset = SbpiInstr; offset <= Ints; offset += 4)
            {
                RegistersCollection.DefineRegister(offset)
                    .WithValueField(0, 32, valueProviderCallback: _ => 0, name: "NOT_MODELLED");
            }
        }

        private const int NumberOfPages = 64;
        private const long SwLock0 = 0x0;
        private const long SbpiInstr = 0x100;
        private const long Ints = 0x170;
    }
}
