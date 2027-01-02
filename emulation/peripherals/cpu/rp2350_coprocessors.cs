/**
 * rp2350_coprocessors.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Antmicro.Migrant;
using Antmicro.Migrant.Hooks;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.CPU;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Emulates RP2350 Cortex-M33 coprocessors which are not implemented by Renode, which
    // raises NOCP UsageFault for any coprocessor other than FPU.
    //
    // Instructions can't be skipped from pre-opcode hooks (the instruction still executes),
    // so memories holding code are scanned when the machine starts and every coprocessor
    // instruction gets an address hook which emulates it and moves PC past it. Pre-opcode
    // hook reports instructions missed by the scan (e.g. code copied to RAM at runtime)
    // and hooks them for the next execution.
    //
    // p0 - GPIO coprocessor: fast access to SIO GPIO registers of the executing core.
    // p4 - DCP (double coprocessor), see RP2350DoubleCoprocessor. Each core has two instances,
    // p5   p4 is the one of the current security state. p5 is the Non-secure one for Secure code.
    //      CPACR and NSACR are checked as measured with tests/hardware/dcp_questions.
    // p7 - RCP (redundancy coprocessor): used by bootrom for glitch hardening. Canary and
    //      boolean checks always pass, canary reads return 0, salt is reported as
    //      initialised as it is after bootrom boot (core 1 waits for it before it
    //      listens for the launch sequence).
    public class RP2350Coprocessors : IPeripheral
    {
        public RP2350Coprocessors(IMachine machine, RP2350CortexM cpu0, RP2350CortexM cpu1, RP2350SIO sio)
        {
            this.machine = machine;
            this.sio = sio;
            cpus = new[] { cpu0, cpu1 };
            SubscribeStateChanged();
        }

        public void Reset()
        {
        }

        // Code that the startup of a program copies from flash (source) to RAM (target). Its instructions are hooked at the target
        // before they get there, a hook at anything else does nothing. Used by loadFirmware
        public void AddCopiedCode(ulong source, ulong target, ulong size)
        {
            copiedCode.Add(new[] { source, target, size });
        }

        public void ClearCopiedCode()
        {
            copiedCode.Clear();
        }

        public void ScanMemories()
        {
            foreach (var code in copiedCode)
            {
                Scan(code[0], code[2], code[1]);
            }
            foreach (var region in CodeRegions)
            {
                Scan(region.Key, region.Value);
            }
        }

        // Handlers of StateChanged are not a part of a snapshot. The hooks follow when the machine
        // starts, the cores do not accept them yet.
        [PostDeserialization]
        private void SubscribeStateChanged()
        {
            machine.StateChanged += OnMachineStateChanged;
        }

        private void OnMachineStateChanged(IMachine source, MachineStateChangedEventArgs args)
        {
            if (args.CurrentState == MachineStateChangedEventArgs.State.Started)
            {
                HookPreOpcode();
                ScanMemories();
            }
        }

        // Runs at the first start of the machine and at the first one after Load, which clears preOpcodeHooked
        private void HookPreOpcode()
        {
            if (preOpcodeHooked)
            {
                return;
            }
            preOpcodeHooked = true;
            // Renode restores the descriptions of address hooks, but does not set them in the core. A hook
            // added at such an address would never be called, so the old ones are removed first.
            foreach (var address in hooked)
            {
                foreach (var cpu in cpus)
                {
                    cpu.RemoveHooksAt(address);
                }
            }
            hooked.Clear();
            foreach (var cpu in cpus)
            {
                var core = cpu;
                // Renode does not create this list after Load, adding a hook throws then
                PreOpcodeExecutionHooks(core) ??= new List<Action<ulong, ulong>>();
                core.EnablePreOpcodeExecutionHooks(true);
                // Hook receives 32-bit Thumb instructions with the first halfword in bits 31:16.
                // 111x 11xx xxxx xxxx: coprocessor, floating point and vector instructions. Bit 11 of
                // the second halfword leaves out p8-p15, a call for every FPU instruction would be slow.
                core.AddPreOpcodeExecutionHook(CoprocessorSpace << 16 | 0x800, CoprocessorSpace << 16, (pc, opcode) => OnUnhookedInstruction(core, pc));
            }
        }

        private void Scan(ulong start, ulong size)
        {
            Scan(start, size, start);
        }

        private void Scan(ulong start, ulong size, ulong target)
        {
            var memory = machine.SystemBus.ReadBytes(start, (int)size, context: cpus[0]);
            var found = 0;
            for (var offset = 0; offset + 3 < memory.Length;)
            {
                var firstHalfword = (uint)(memory[offset] | (memory[offset + 1] << 8));
                if ((firstHalfword & 0xF800) < 0xE800)
                {
                    offset += 2;
                    continue;
                }
                var secondHalfword = (uint)(memory[offset + 2] | (memory[offset + 3] << 8));
                if (IsEmulated(firstHalfword, secondHalfword) && Hook(target + (ulong)offset))
                {
                    found++;
                }
                offset += 4;
            }
            this.Log(LogLevel.Debug, "Hooked {0} coprocessor instructions in 0x{1:X}-0x{2:X}", found, target, target + size - 1);
        }

        private static bool IsEmulated(uint firstHalfword, uint secondHalfword)
        {
            if ((firstHalfword & CoprocessorSpace) != CoprocessorSpace)
            {
                return false;
            }
            var coprocessor = (secondHalfword >> 8) & 0xf;
            return coprocessor == GpioCoprocessor || coprocessor == DcpCoprocessor || coprocessor == NonSecureDcpCoprocessor || coprocessor == RcpCoprocessor;
        }

        private bool Hook(ulong address)
        {
            if (!hooked.Add(address))
            {
                return false;
            }
            foreach (var cpu in cpus)
            {
                cpu.AddHook(address, (core, pc) => Emulate((RP2350CortexM)core, pc));
            }
            return true;
        }

        private void OnUnhookedInstruction(RP2350CortexM cpu, ulong pc)
        {
            var firstHalfword = (uint)machine.SystemBus.ReadWord(pc, cpu);
            var secondHalfword = (uint)machine.SystemBus.ReadWord(pc + 2, cpu);
            if (!IsEmulated(firstHalfword, secondHalfword) || hooked.Contains(pc))
            {
                return;
            }
            this.Log(LogLevel.Warning, "{0}: coprocessor instruction 0x{1:X4} 0x{2:X4} at 0x{3:X} was not found by memory scan, it faults now and is emulated from the next execution",
                cpu.GetName(), firstHalfword, secondHalfword, pc);
            Hook(pc);
        }

        private void Emulate(RP2350CortexM cpu, ulong pc)
        {
            var next = pc;
            // Execution resumes past the hook of the instruction PC is set to, so consecutive
            // coprocessor instructions are emulated at once.
            while (true)
            {
                var firstHalfword = (uint)machine.SystemBus.ReadWord(next, cpu);
                var secondHalfword = (uint)machine.SystemBus.ReadWord(next + 2, cpu);
                // An instruction that is not allowed is left to the core, which raises NOCP for it
                if (!IsEmulated(firstHalfword, secondHalfword) || !IsAllowed(cpu, (secondHalfword >> 8) & 0xf))
                {
                    break;
                }
                switch ((secondHalfword >> 8) & 0xf)
                {
                    case GpioCoprocessor:
                        EmulateGpio(cpu, next, firstHalfword, secondHalfword);
                        break;
                    case DcpCoprocessor:
                    case NonSecureDcpCoprocessor:
                        EmulateDcp(cpu, next, firstHalfword, secondHalfword);
                        break;
                    default:
                        EmulateRcp(cpu, next, firstHalfword, secondHalfword);
                        break;
                }
                next += 4;
            }
            if (next != pc)
            {
                cpu.PC = next;
            }
        }

        private void EmulateGpio(RP2350CortexM cpu, ulong pc, uint firstHalfword, uint secondHalfword)
        {
            var rt = (int)((secondHalfword >> 12) & 0xf);
            var crm = secondHalfword & 0xf;
            if (IsMcrOrMrc(firstHalfword))
            {
                var opc1 = (firstHalfword >> 5) & 0x7;
                if (IsMrc(firstHalfword, secondHalfword))
                {
                    // gpioc_*_get
                    cpu.SetRegister(rt, sio.ReadGpio(GpioRegisterFromCrm(crm)));
                }
                else if (opc1 <= 3)
                {
                    // gpioc_{lo,hi}_{out,oe}_{put,xor,set,clr}
                    sio.WriteGpio(GpioRegisterFromCrm(crm), (RP2350SIO.GpioOperation)opc1, Register(cpu, rt));
                }
                else if (opc1 >= 5)
                {
                    // gpioc_bit_{out,oe}_{xor,set,clr}
                    WriteGpioBit(crm, (RP2350SIO.GpioOperation)(opc1 - 4), Register(cpu, rt));
                }
                return;
            }

            var rt2 = (int)(firstHalfword & 0xf);
            var operation = (secondHalfword >> 4) & 0xf;
            if (IsMrrc(firstHalfword))
            {
                // gpioc_hilo_*_get
                cpu.SetRegister(rt, sio.ReadGpio(GpioRegisterFromCrm(crm)));
                cpu.SetRegister(rt2, sio.ReadGpio(GpioRegisterFromCrm(crm + 1)));
            }
            else if (!IsMcrr(firstHalfword))
            {
                ReportUnhandled(cpu, pc, firstHalfword, secondHalfword);
            }
            else if (operation <= 3)
            {
                // gpioc_hilo_{out,oe}_{put,xor,set,clr}
                sio.WriteGpio(GpioRegisterFromCrm(crm), (RP2350SIO.GpioOperation)operation, Register(cpu, rt));
                sio.WriteGpio(GpioRegisterFromCrm(crm + 1), (RP2350SIO.GpioOperation)operation, Register(cpu, rt2));
            }
            else if (operation == 4)
            {
                // gpioc_bit_{out,oe}_put
                WriteGpioBit(crm, Register(cpu, rt2) != 0 ? RP2350SIO.GpioOperation.Set : RP2350SIO.GpioOperation.Clear, Register(cpu, rt));
            }
            else if (operation <= 7)
            {
                // gpioc_bit_{out,oe}_{xor,set,clr}2
                if (Register(cpu, rt2) != 0)
                {
                    WriteGpioBit(crm, (RP2350SIO.GpioOperation)(operation - 4), Register(cpu, rt));
                }
            }
            else if (operation <= 11)
            {
                // gpioc_index_{out,oe}_{put,xor,set,clr}
                var index = Register(cpu, rt2);
                sio.WriteGpio(GpioRegisterFromCrm(crm + (index == 0 ? 0u : 1u)), (RP2350SIO.GpioOperation)(operation - 8), Register(cpu, rt));
            }
            else
            {
                ReportUnhandled(cpu, pc, firstHalfword, secondHalfword);
            }
        }

        private void WriteGpioBit(uint crm, RP2350SIO.GpioOperation operation, uint pin)
        {
            var register = GpioRegisterFromCrm(crm + (pin < 32 ? 0u : 1u));
            sio.WriteGpio(register, operation, 1u << (int)(pin % 32));
        }

        private static RP2350SIO.GpioRegister GpioRegisterFromCrm(uint crm)
        {
            switch (crm)
            {
                case 0: return RP2350SIO.GpioRegister.OutLo;
                case 1: return RP2350SIO.GpioRegister.OutHi;
                case 4: return RP2350SIO.GpioRegister.OeLo;
                case 5: return RP2350SIO.GpioRegister.OeHi;
                case 8: return RP2350SIO.GpioRegister.InLo;
                default: return RP2350SIO.GpioRegister.InHi;
            }
        }

        // Measured only for the DCP, so the other coprocessors are always allowed
        private static bool IsAllowed(RP2350CortexM cpu, uint coprocessor)
        {
            if (coprocessor != DcpCoprocessor && coprocessor != NonSecureDcpCoprocessor)
            {
                return true;
            }
            var secure = cpu.SecureState;
            if (!secure && (coprocessor == NonSecureDcpCoprocessor || ((uint)cpu.NSACR.RawValue & (1u << (int)coprocessor)) == 0))
            {
                return false;
            }
            var access = (uint)(secure ? cpu.CPACR : cpu.CPACR_NS).RawValue >> (int)(2 * coprocessor) & 0x3;
            return access == FullAccess || (access == PrivilegedAccess && IsPrivileged(cpu));
        }

        private static bool IsPrivileged(CortexM cpu)
        {
            // Handler mode or nPRIV of CONTROL
            return (cpu.XProgramStatusRegister & 0x1ff) != 0 || ((uint)cpu.Control.RawValue & 1) == 0;
        }

        private void EmulateDcp(RP2350CortexM cpu, ulong pc, uint firstHalfword, uint secondHalfword)
        {
            var secure = ((secondHalfword >> 8) & 0xf) == DcpCoprocessor && cpu.SecureState;
            var dcp = secure ? cpu.SecureDcp : cpu.NonSecureDcp;
            var rt = (int)((secondHalfword >> 12) & 0xf);
            var rt2 = (int)(firstHalfword & 0xf);
            var operation = (secondHalfword >> 4) & 0xf;
            var crm = secondHalfword & 0xf;
            // MRC2 and MRRC2 read without a change of the engaged flag
            var second = (firstHalfword & 0x1000) != 0;
            if (IsMrc(firstHalfword, secondHalfword))
            {
                var value = 0u;
                var known = (firstHalfword & 0xEF) == 0 && dcp.TryRead(crm, operation >> 1, second, out value);
                SetRegisterOrFlags(cpu, rt, value);
                if (known)
                {
                    return;
                }
            }
            else if (IsMrrc(firstHalfword))
            {
                var known = dcp.TryRead(operation, crm, second, out var low, out var high);
                cpu.SetRegister(rt, low);
                cpu.SetRegister(rt2, high);
                if (known)
                {
                    return;
                }
            }
            else if (!second && IsMcrr(firstHalfword))
            {
                if (dcp.TryWrite(operation, crm, Register(cpu, rt), Register(cpu, rt2)))
                {
                    return;
                }
            }
            else if (!second && IsMcrOrMrc(firstHalfword) && (secondHalfword & 0x10) == 0)
            {
                // CDP
                if (dcp.TryExecute((firstHalfword >> 4) & 0xf, crm, operation >> 1))
                {
                    return;
                }
            }
            ReportUnhandled(cpu, pc, firstHalfword, secondHalfword);
        }

        private void ReportUnhandled(RP2350CortexM cpu, ulong pc, uint firstHalfword, uint secondHalfword)
        {
            if (reportedUnhandled.Add(pc))
            {
                this.Log(LogLevel.Warning, "{0}: coprocessor p{1} instruction 0x{2:X4} 0x{3:X4} at 0x{4:X} is not emulated, skipping it",
                    cpu.GetName(), (secondHalfword >> 8) & 0xf, firstHalfword, secondHalfword, pc);
            }
        }

        private static uint Register(RP2350CortexM cpu, int register)
        {
            return (uint)cpu.GetRegister(register).RawValue;
        }

        // MCR/MRC(2): 111x 1110 xxxx xxxx, second halfword bit 4 set
        private static bool IsMcrOrMrc(uint firstHalfword)
        {
            return (firstHalfword & 0xEF00) == 0xEE00;
        }

        private static bool IsMrc(uint firstHalfword, uint secondHalfword)
        {
            return IsMcrOrMrc(firstHalfword) && (firstHalfword & 0x10) != 0 && (secondHalfword & 0x10) != 0;
        }

        // MCRR/MRRC(2): 111x 1100 010L xxxx
        private static bool IsMcrr(uint firstHalfword)
        {
            return (firstHalfword & 0xEFF0) == 0xEC40;
        }

        private static bool IsMrrc(uint firstHalfword)
        {
            return (firstHalfword & 0xEFF0) == 0xEC50;
        }

        private void EmulateRcp(RP2350CortexM cpu, ulong pc, uint firstHalfword, uint secondHalfword)
        {
            if (firstHalfword == RcpPanicFirstHalfword && secondHalfword == RcpPanicSecondHalfword)
            {
                // Hardware stops the core here
                if (reportedPanics.Add(pc))
                {
                    this.Log(LogLevel.Error, "{0}: rcp_panic at 0x{1:X}, a check of the bootrom failed", cpu.GetName(), pc);
                }
                return;
            }

            if (!IsMrc(firstHalfword, secondHalfword))
            {
                // canary/boolean/count checks, salt writes, panics, delays
                return;
            }

            var rt = (int)((secondHalfword >> 12) & 0xf);
            var opc1 = (firstHalfword >> 5) & 0x7;
            // MRC p7, #1, Rt, c0, c0, #0: salt status of the executing core as a boolean
            // pattern, otherwise a canary value which can be anything as checks always pass
            var value = opc1 == 1 ? RcpTrue : 0u;
            SetRegisterOrFlags(cpu, rt, value);
        }

        // Result of MRC
        private static void SetRegisterOrFlags(RP2350CortexM cpu, int register, uint value)
        {
            if (register == 15)
            {
                // APSR_nzcv destination, bits 31:28 of the value land in NZCV flags
                cpu.CPSR = (cpu.CPSR & ~ApsrFlagsMask) | (value & ApsrFlagsMask);
                return;
            }
            cpu.SetRegister(register, value);
        }

        private readonly IMachine machine;
        private readonly RP2350SIO sio;
        private readonly RP2350CortexM[] cpus;
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "preOpcodeExecutionHooks")]
        private static extern ref List<Action<ulong, ulong>> PreOpcodeExecutionHooks(TranslationCPU cpu);

        [Transient]
        private bool preOpcodeHooked;
        private readonly List<ulong[]> copiedCode = new List<ulong[]>();
        private readonly HashSet<ulong> hooked = new HashSet<ulong>();
        private readonly HashSet<ulong> reportedUnhandled = new HashSet<ulong>();
        private readonly HashSet<ulong> reportedPanics = new HashSet<ulong>();

        // bootrom, flash, SRAM
        private static readonly Dictionary<ulong, ulong> CodeRegions = new Dictionary<ulong, ulong>
        {
            { 0x00000000, 0x8000 },
            { 0x10000000, 0x400000 },
            { 0x20000000, 0x82000 },
        };

        private const ulong CoprocessorSpace = 0xEC00;
        private const uint GpioCoprocessor = 0;
        private const uint DcpCoprocessor = 4;
        private const uint PrivilegedAccess = 1;
        private const uint FullAccess = 3;
        private const uint NonSecureDcpCoprocessor = 5;
        private const uint RcpCoprocessor = 7;
        private const uint ApsrFlagsMask = 0xF0000000;
        // RCP boolean true, salt of both cores is initialised after bootrom boot
        private const uint RcpTrue = 0xa500a500;
        // MCR p7, #0, r0, c0, c0, #1
        private const uint RcpPanicFirstHalfword = 0xee00;
        private const uint RcpPanicSecondHalfword = 0x0720;
    }
}
