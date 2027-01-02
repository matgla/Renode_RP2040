/**
 * rp2350_otp.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Utilities;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // OTP of RP2350 (datasheet 13): 4096 rows of 24 bits, the registers and the four read windows.
    //
    // Reads, locks and the values after a reset are measured with tests/hardware/otp_questions. Programming, hard locks of
    // other pages, keys and critical flags follow the datasheet, because trying them on a chip can not be undone.
    //
    // Programming knows only the SBPI instructions that otp_access of the bootrom sends, it is done at once.
    public class RP2350OTP : RP2040PeripheralBase
    {
        // rosc_calib is in kHz, lposc_calib in Hz. With persistentFile the rows are loaded from this file, if it exists, and every
        // programming is saved to it
        public RP2350OTP(IMachine machine, ulong address, ulong chipId = DefaultChipId, ulong randIdLow = DefaultRandIdLow,
            ulong randIdHigh = DefaultRandIdHigh, ushort roscCalib = 11000, ushort lposcCalib = 32768, ushort numGpios = 30,
            string persistentFile = null) : base(machine, address)
        {
            this.persistentFile = string.IsNullOrEmpty(persistentFile) ? null : persistentFile;
            IRQ = new GPIO();

            // The registers repeat in the whole lower half (measured)
            for (var mirror = address + MirrorSize; mirror < address + DataOffset; mirror += MirrorSize)
            {
                sysbus.Register(this, new BusMultiRegistration(mirror, aliasSize, "MIRROR"));
                sysbus.Register(this, new BusMultiRegistration(mirror + xorAliasOffset, aliasSize, "XOR"));
                sysbus.Register(this, new BusMultiRegistration(mirror + setAliasOffset, aliasSize, "SET"));
                sysbus.Register(this, new BusMultiRegistration(mirror + clearAliasOffset, aliasSize, "CLEAR"));
            }
            sysbus.Register(this, new BusMultiRegistration(address + DataOffset, DataSize, "DATA"));

            WriteFactoryRows(chipId, randIdLow, randIdHigh, roscCalib, lposcCalib, numGpios);
            if (this.persistentFile != null && File.Exists(this.persistentFile))
            {
                ReadRows(this.persistentFile);
            }

            DefineRegisters();
            Reset();
        }

        // The array keeps its content. Everything that the power-up state machine reads from it is read again
        public override void Reset()
        {
            lock (sync)
            {
                // The next boot ignores the vectors when NEXT was set
                var ignoreVectors = bootdisNow || bootdisNext;
                base.Reset();
                bootdisNow = ignoreVectors;
                bootdisNext = false;
                debugEnable = 0;
                debugEnableLock = 0;
                interrupts = 0;
                Array.Clear(sbpiWriteData, 0, sbpiWriteData.Length);
                Array.Clear(sbpiReadData, 0, sbpiReadData.Length);
                Array.Clear(dap, 0, dap.Length);
                Array.Clear(pmc, 0, pmc.Length);
                Array.Clear(enteredKey, 0, enteredKey.Length);
                sbpiStatus = 0;
                oscillatorSeen = true;
                ReadConfiguration();
            }
            UpdateInterrupt();
        }

        // Lines "row value" with the 24 bits of a row, or "row ecc value" with 16 bits that are encoded. Other rows do not
        // change. Afterwards the block is as after its reset, so the locks and flags from the file work at once
        public void LoadRows(ReadFilePath file)
        {
            ReadRows(file);
            SavePersistentFile();
            Reset();
        }

        // All rows that are not 0
        public void SaveRows(WriteFilePath file)
        {
            WriteRows(file);
        }

        // The content without any permissions
        public uint GetRow(uint row)
        {
            CheckRow(row);
            return rows[row];
        }

        // CHIPID0-3. The bootrom copies it to boot RAM when it boots, so a new value is seen by firmware after the next boot
        public ulong ChipId
        {
            get
            {
                lock (sync)
                {
                    ulong chipId = 0;
                    for (var i = 0; i < 4; ++i)
                    {
                        OtpEcc.TryDecode(rows[ChipIdRow + i], out var data);
                        chipId |= (ulong)data << 16 * i;
                    }
                    return chipId;
                }
            }
            set
            {
                lock (sync)
                {
                    WriteChipId(value);
                    WriteInfoCrc();
                    SavePersistentFile();
                }
            }
        }

        public GPIO IRQ { get; }

        public override void WriteDoubleWord(long offset, uint value)
        {
            if (IsAllowed(offset, true))
            {
                base.WriteDoubleWord(offset, value);
            }
        }

        public override uint ReadDoubleWord(long offset)
        {
            return IsAllowed(offset, false) ? base.ReadDoubleWord(offset) : 0;
        }

        // A write to a lock is ORed with its value, this is also true for the written value of every alias (measured: CLEAR
        // with 0xf locks the page)
        public override void WriteDoubleWordXor(long offset, uint value)
        {
            if (offset < SbpiInstr)
            {
                WriteDoubleWord(offset, value);
            }
            else if (IsAllowed(offset, true))
            {
                base.WriteDoubleWordXor(offset, value);
            }
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (offset < SbpiInstr)
            {
                WriteDoubleWord(offset, value);
            }
            else if (IsAllowed(offset, true))
            {
                base.WriteDoubleWordSet(offset, value);
            }
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (offset < SbpiInstr)
            {
                WriteDoubleWord(offset, value);
            }
            else if (IsAllowed(offset, true))
            {
                base.WriteDoubleWordClear(offset, value);
            }
        }

        public override uint ReadDoubleWordXor(long offset)
        {
            return ReadDoubleWord(offset);
        }

        public override uint WriteDoubleWordSet(long offset)
        {
            return ReadDoubleWord(offset);
        }

        public override uint ReadDoubleWordClear(long offset)
        {
            return ReadDoubleWord(offset);
        }

        public override byte ReadByte(long offset)
        {
            return (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        }

        public override ushort ReadWord(long offset)
        {
            return (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        }

        // The APB replicates a narrow value over all bytes
        public override void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public override void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        [ConnectionRegion("MIRROR")]
        public uint ReadDoubleWordMirror(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("MIRROR")]
        public void WriteDoubleWordMirror(long offset, uint value)
        {
            WriteDoubleWord(offset, value);
        }

        // A narrow read returns its bytes of the word (measured)
        [ConnectionRegion("DATA")]
        public byte ReadByteData(long offset)
        {
            return (byte)(ReadDoubleWordData(offset & ~3L) >> (int)(offset & 3) * 8);
        }

        [ConnectionRegion("DATA")]
        public ushort ReadWordData(long offset)
        {
            return (ushort)(ReadDoubleWordData(offset & ~3L) >> (int)(offset & 3) * 8);
        }

        [ConnectionRegion("DATA")]
        public uint ReadDoubleWordData(long offset)
        {
            var guarded = (offset & GuardedWindow) != 0;
            var raw = (offset & RawWindow) != 0;
            var position = (int)(offset & (RawWindow - 1));

            if (!userInterface.Value)
            {
                RaiseInterrupt(Interrupt.DataWithoutDctrl);
                throw BusFault("Read of OTP data at 0x{0:X} while USR.DCTRL is 0", offset);
            }
            if (!raw && position >= NumberOfRows * 2)
            {
                throw BusFault("Read after the end of the ECC window of OTP data, at 0x{0:X}", offset);
            }

            var row = raw ? position / 4 : position / 2;
            var secure = IsSecureAccess();
            if (!IsReadable(row, secure) || (!raw && !IsReadable(row + 1, secure)))
            {
                RaiseInterrupt(secure ? Interrupt.SecureReadFail : Interrupt.NonSecureReadFail);
                this.Log(LogLevel.Debug, "Read of locked row 0x{0:X}", row);
                return guarded ? throw BusFault("Guarded read of locked OTP row 0x{0:X}", row) : uint.MaxValue;
            }
            if (raw)
            {
                return rows[row];
            }

            var correct = OtpEcc.TryDecode(rows[row], out var low);
            correct &= OtpEcc.TryDecode(rows[row + 1], out var high);
            if (guarded && !correct)
            {
                throw BusFault("Guarded read of OTP row 0x{0:X} or the next one, which has an error that can not be corrected", row);
            }
            return low | (uint)high << 16;
        }

        [ConnectionRegion("DATA")]
        public void WriteByteData(long offset, byte value)
        {
            WriteDoubleWordData(offset, value);
        }

        [ConnectionRegion("DATA")]
        public void WriteWordData(long offset, ushort value)
        {
            WriteDoubleWordData(offset, value);
        }

        [ConnectionRegion("DATA")]
        public void WriteDoubleWordData(long offset, uint value)
        {
            throw BusFault("Write to the read-only OTP data at 0x{0:X}", offset);
        }

        protected override uint WriteOneToClearMask(long offset)
        {
            switch (offset)
            {
                case SbpiStatus: return SbpiStatusClearable;
                case Dbg: return 1u << 2;
                case Bootdis: return 1u;
                case Intr: return ClearableInterrupts;
                default: return 0;
            }
        }

        private void DefineRegisters()
        {
            for (var i = 0; i < NumberOfPages; ++i)
            {
                var page = i;
                // Bits 1:0 SEC, 3:2 NSEC. SEC is read only for Non-secure code
                DefineStored(4 * page, "SW_LOCK", () => softLocks[page], value =>
                {
                    lock (sync)
                    {
                        softLocks[page] |= value & (IsSecureAccess() ? 0xfu : 0xcu);
                    }
                });
            }

            DefineStored(SbpiInstr, "SBPI_INSTR", () => sbpiInstruction, ExecuteSbpi);
            for (var i = 0; i < SbpiDataWords; ++i)
            {
                var index = i;
                DefineStored(SbpiWdata0 + 4 * i, "SBPI_WDATA", () => sbpiWriteData[index], value => sbpiWriteData[index] = value);
                DefineStored(SbpiRdata0 + 4 * i, "SBPI_RDATA", () =>
                {
                    var value = sbpiReadData[index];
                    sbpiReadData[index] = 0;
                    return value;
                });
            }
            DefineStored(SbpiStatus, "SBPI_STATUS", () => sbpiStatus | SbpiIdle, value => sbpiStatus &= ~(value & SbpiStatusClearable));

            RegistersCollection.DefineRegister(Usr, 1)
                .WithFlag(0, out userInterface, name: "DCTRL")
                .WithReservedBits(1, 3)
                .WithFlag(4, name: "PD")
                .WithReservedBits(5, 27);

            DefineStored(Dbg, "DBG", () => DbgIdle | (oscillatorSeen ? 1u << 2 : 0) | (rma ? 1u << 12 : 0),
                value => oscillatorSeen &= (value & 1u << 2) == 0);
            // No name in the datasheet, the value is measured
            DefineStored(UnnamedRegister, "UNNAMED", () => 0x3000);
            RegistersCollection.DefineRegister(Bist, 0x0fff0000)
                .WithValueField(0, 13, FieldMode.Read, valueProviderCallback: _ => 0, name: "CNT")
                .WithReservedBits(13, 3)
                .WithValueField(16, 12, name: "CNT_MAX")
                .WithFlag(28, name: "CNT_ENA")
                .WithFlag(29, FieldMode.Write, name: "CNT_CLR")
                .WithFlag(30, FieldMode.Read, valueProviderCallback: _ => false, name: "CNT_FAIL")
                .WithReservedBits(31, 1);

            for (var i = 0; i < KeyWords; ++i)
            {
                var index = i;
                DefineStored(CrtKeyW0 + 4 * i, "CRT_KEY_W", () => 0, value => enteredKey[index] = value);
            }
            DefineStored(Critical, "CRITICAL", () => critical);
            DefineStored(KeyValid, "KEY_VALID", () => keyValid);
            DefineStored(Debugen, "DEBUGEN", () => debugEnable,
                value => debugEnable = (debugEnable & debugEnableLock) | (value & DebugFeatures & ~debugEnableLock));
            DefineStored(DebugenLock, "DEBUGEN_LOCK", () => debugEnableLock, value => debugEnableLock |= value & DebugFeatures);
            DefineStored(Archsel, "ARCHSEL", () => architecture, value =>
            {
                if (ArmForced)
                {
                    return;
                }
                architecture = value & 3;
                WarnAboutArchitecture();
            });
            // There are only Arm cores
            DefineStored(ArchselStatus, "ARCHSEL_STATUS", () => 0);
            DefineStored(Bootdis, "BOOTDIS", () => (bootdisNow ? 1u : 0) | (bootdisNext ? 2u : 0), value =>
            {
                bootdisNow &= (value & 1) == 0;
                bootdisNext |= (value & 2) != 0;
            });

            // SBPI_FLAG_N, bit 0, is 0: the flag is set while nothing is executed
            DefineStored(Intr, "INTR", () => interrupts, value =>
            {
                lock (sync)
                {
                    interrupts &= ~(value & ClearableInterrupts);
                }
                UpdateInterrupt();
            });
            RegistersCollection.DefineRegister(Inte)
                .WithValueField(0, 5, out interruptEnable, name: "INTE")
                .WithReservedBits(5, 27)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            RegistersCollection.DefineRegister(Intf)
                .WithValueField(0, 5, out interruptForce, name: "INTF")
                .WithReservedBits(5, 27)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            DefineStored(Ints, "INTS", () => InterruptStatus);
            // "OTPC", no name in the datasheet (measured)
            DefineStored(Identification, "IDENTIFICATION", () => 0x4f545043);
        }

        private void DefineStored(long offset, string name, Func<uint> read, Action<uint> write = null)
        {
            RegistersCollection.DefineRegister(offset)
                .WithValueField(0, 32, valueProviderCallback: _ => read(), writeCallback: (_, value) => write?.Invoke((uint)value), name: name);
        }

        // Non-secure code can use the locks and read the flags, a write to another register does nothing. The registers of
        // programming, keys and interrupts give it a bus fault [datasheet 13.3.2, which registers exactly is an assumption]
        private bool IsAllowed(long offset, bool write)
        {
            if (offset < SbpiInstr || IsSecureAccess())
            {
                return true;
            }
            if (offset <= Usr || (offset >= CrtKeyW0 && offset < CrtKeyW0 + 4 * KeyWords) || (offset >= Intr && offset <= Ints))
            {
                throw BusFault("Non-secure access to the OTP register at 0x{0:X}", offset);
            }
            return !write;
        }

        // Accesses that do not come from a core, for example from the monitor, are Secure
        private bool IsSecureAccess()
        {
            return !(sysbus.TryGetCurrentCPU(out var cpu) && cpu is CortexM core && !core.SecureState);
        }

        private BusAccessException BusFault(string message, long value)
        {
            this.Log(LogLevel.Debug, message, value);
            return new BusAccessException(BusAccessError.GenericError);
        }

        private void RaiseInterrupt(Interrupt interrupt)
        {
            lock (sync)
            {
                interrupts |= 1u << (int)interrupt;
            }
            UpdateInterrupt();
        }

        private uint InterruptStatus => (interrupts & (uint)interruptEnable.Value) | (uint)interruptForce.Value;

        private void UpdateInterrupt()
        {
            IRQ.Set(InterruptStatus != 0);
        }

        // --- Permissions ---

        private bool IsReadable(int row, bool secure)
        {
            // The lock words can always be read (measured with SW_LOCK62 and 63)
            return row >= FirstLockRow || (!IsHiddenKey(row) && GetPageLock(row / RowsPerPage, secure) < Inaccessible);
        }

        // Only Secure code can program. A lock word is protected by the lock of the page that it describes
        private bool IsWritable(int row)
        {
            var page = row >= FirstLockRow ? (row - FirstLockRow) / 2 : row / RowsPerPage;
            return !IsHiddenKey(row) && GetPageLock(page, true) == ReadWrite;
        }

        // 0: read and write, 1: read only, 2 and 3: inaccessible
        private uint GetPageLock(int page, bool secure)
        {
            if (rma && page >= FirstRmaPage && page <= KeyPage)
            {
                return Inaccessible;
            }
            return Math.Max(softLocks[page] >> (secure ? 0 : 2) & 3, GetKeyLock(page));
        }

        private uint GetKeyLock(int page)
        {
            var writeKey = keyLocks[page] & 7;
            var readKey = keyLocks[page] >> 3 & 7;
            if (writeKey == 0 && readKey == 0)
            {
                return ReadWrite;
            }
            if (IsKeyEntered(writeKey))
            {
                return ReadWrite;
            }
            if (IsKeyEntered(readKey))
            {
                return ReadOnly;
            }
            return (keyLocks[page] >> 6 & 1) != 0 ? Inaccessible : ReadOnly;
        }

        // Index 7 is never right, it has no key
        private bool IsKeyEntered(uint index)
        {
            return index >= 1 && index <= NumberOfKeys && (keyValid >> (int)index & 1) != 0
                && Enumerable.Range(0, KeyWords).All(word => keys[(index - 1) * KeyWords + word] == enteredKey[word]);
        }

        // A key with its valid bit can not be read or written by software
        private bool IsHiddenKey(int row)
        {
            var index = 0;
            if (row >= FirstKeyRow && row < FirstKeyRow + NumberOfKeys * RowsPerKey)
            {
                index = (row - FirstKeyRow) / RowsPerKey + 1;
            }
            else if (row >= FirstKeyValidRow && row < FirstKeyValidRow + NumberOfKeys)
            {
                index = row - FirstKeyValidRow + 1;
            }
            return index != 0 && (keyValid >> index & 1) != 0;
        }

        // What the power-up state machine does (datasheet 13.3.4)
        private void ReadConfiguration()
        {
            critical = (Vote(Crit1Row, 8, 3) & 0x7f) | (Vote(Crit0Row, 8, 3) & 3) << 16;

            // Bit 0 is set also on a chip without keys (measured)
            keyValid = 1;
            for (var i = 0; i < NumberOfKeys; ++i)
            {
                keyValid |= (Majority(rows[FirstKeyValidRow + i]) & 1) << (i + 1);
                for (var word = 0; word < KeyWords; ++word)
                {
                    OtpEcc.TryDecode(rows[FirstKeyRow + i * RowsPerKey + 2 * word], out var low);
                    OtpEcc.TryDecode(rows[FirstKeyRow + i * RowsPerKey + 2 * word + 1], out var high);
                    keys[i * KeyWords + word] = low | (uint)high << 16;
                }
            }

            for (var page = 0; page < NumberOfPages; ++page)
            {
                keyLocks[page] = Majority(rows[FirstLockRow + 2 * page]);
                softLocks[page] = Majority(rows[FirstLockRow + 2 * page + 1]) & 0xf;
            }
            rma = (keyLocks[NumberOfPages - 1] & 0x80) != 0;

            architecture = !ArmForced && (critical & 1u << 3) != 0 ? 3u : 0;
            WarnAboutArchitecture();
        }

        // SECURE_BOOT_ENABLE and RISCV_DISABLE. ARM_DISABLE has no effect since stepping A3
        private bool ArmForced => (critical & (1u << 0 | 1u << 17)) != 0;

        private void WarnAboutArchitecture()
        {
            if (architecture != 0)
            {
                this.Log(LogLevel.Warning, "RISC-V cores are selected, but they are not modelled. Arm cores are used");
            }
        }

        // Bits that are set in at least "needed" of "count" rows
        private uint Vote(int first, int count, int needed)
        {
            var result = 0u;
            for (var bit = 0; bit < RowBits; ++bit)
            {
                if (Enumerable.Range(first, count).Count(row => (rows[row] >> bit & 1) != 0) >= needed)
                {
                    result |= 1u << bit;
                }
            }
            return result;
        }

        // Three copies of a byte in one row
        private static uint Majority(uint row)
        {
            var a = row & 0xff;
            var b = row >> 8 & 0xff;
            var c = row >> 16 & 0xff;
            return (a & b) | (a & c) | (b & c);
        }

        // --- Programming ---

        // otp_access writes the registers of the DAP (row and data) and of the PMC (settings of the charge pump), one byte each.
        // Then it starts the program of the PMC, polls its busy bit and stops it
        private void ExecuteSbpi(uint value)
        {
            sbpiInstruction = value & ~SbpiExecute;
            if ((value & SbpiExecute) == 0)
            {
                return;
            }
            sbpiStatus |= SbpiDone;
            if (userInterface.Value)
            {
                this.Log(LogLevel.Warning, "SBPI instruction 0x{0:X8} ignored, USR.DCTRL has to be 0", value);
                return;
            }

            var write = (value & 1u << 29) != 0;
            var hasPayload = (value & 1u << 28) != 0;
            var size = (int)(value >> 24 & 0xf) + 1;
            var target = value >> 16 & 0xff;
            var command = value >> 8 & 0xff;
            var registers = target == SbpiTargetDap ? dap : target == SbpiTargetPmc ? pmc : null;

            if (registers != null && hasPayload && write && command >> 6 == 3)
            {
                for (var i = 0; i < size; ++i)
                {
                    registers[(command + i) & 0x3f] = size == 1 ? (byte)value : (byte)(sbpiWriteData[i / 4] >> i % 4 * 8);
                }
            }
            else if (registers != null && hasPayload && !write && command >> 6 == 2)
            {
                // Bit 7 of the PMC register 0x3f is "busy". The program has already ended
                Array.Clear(sbpiReadData, 0, sbpiReadData.Length);
                for (var i = 0; i < size; ++i)
                {
                    var data = (command + i & 0x3f) == PmcStatus && target == SbpiTargetPmc ? 0u : registers[(command + i) & 0x3f];
                    sbpiReadData[i / 4] |= data << i % 4 * 8;
                }
                sbpiStatus |= SbpiReadValid;
            }
            else if (target == SbpiTargetPmc && !hasPayload && command == PmcStart)
            {
                ProgramRow((dap[DapAddressLow] | dap[DapAddressHigh] << 8) & (NumberOfRows - 1),
                    dap[DapDataLow] | (uint)dap[DapDataMiddle] << 8 | (uint)dap[DapDataHigh] << 16);
            }
            else if (!(target == SbpiTargetPmc && !hasPayload && command == PmcStop))
            {
                this.Log(LogLevel.Warning, "Unknown SBPI instruction 0x{0:X8}", value);
            }
        }

        private void ProgramRow(int row, uint value)
        {
            if (!IsWritable(row))
            {
                this.Log(LogLevel.Warning, "Programming of locked row 0x{0:X} ignored", row);
                RaiseInterrupt(Interrupt.ProgramFail);
                return;
            }
            // A bit can only be set
            rows[row] |= value & RowMask;
            this.Log(LogLevel.Debug, "Row 0x{0:X} programmed with 0x{1:X6}, it is 0x{2:X6} now", row, value, rows[row]);
            SavePersistentFile();
        }

        // --- Content ---

        private void WriteFactoryRows(ulong chipId, ulong randIdLow, ulong randIdHigh, ushort roscCalib, ushort lposcCalib, ushort numGpios)
        {
            WriteChipId(chipId);
            for (var i = 0; i < 4; ++i)
            {
                rows[RandIdRow + i] = OtpEcc.Encode((ushort)(randIdLow >> 16 * i));
                rows[RandIdRow + 4 + i] = OtpEcc.Encode((ushort)(randIdHigh >> 16 * i));
            }
            rows[RoscCalibRow] = OtpEcc.Encode(roscCalib);
            rows[LposcCalibRow] = OtpEcc.Encode(lposcCalib);
            rows[NumGpiosRow] = OtpEcc.Encode(numGpios);
            WriteInfoCrc();

            // Locks of a new chip (measured). Page 0 is read only, 1 and 2 are read only for Non-secure code. Key 7 does not exist
            rows[FirstLockRow] = 0x3f3f3f;
            rows[FirstLockRow + 1] = 0x151515;
            rows[FirstLockRow + 2 * 1 + 1] = 0x040404;
            rows[FirstLockRow + 2 * 2 + 1] = 0x040404;
            rows[FirstLockRow + 2 * 62 + 1] = 0x040404;
            rows[FirstLockRow + 2 * 63 + 1] = 0x141414;
        }

        private void WriteChipId(ulong chipId)
        {
            for (var i = 0; i < 4; ++i)
            {
                rows[ChipIdRow + i] = OtpEcc.Encode((ushort)(chipId >> 16 * i));
            }
        }

        private void WriteInfoCrc()
        {
            var crc = CalculateInfoCrc();
            rows[InfoCrcRow] = OtpEcc.Encode((ushort)crc);
            rows[InfoCrcRow + 1] = OtpEcc.Encode((ushort)(crc >> 16));
        }

        // Measured: polynomial 0x04c11db7, seed and final XOR all ones, but not reflected, although the datasheet says so
        private uint CalculateInfoCrc()
        {
            var crc = uint.MaxValue;
            for (var row = 0; row < InfoCrcRow; ++row)
            {
                OtpEcc.TryDecode(rows[row], out var data);
                crc = UpdateCrc(UpdateCrc(crc, (byte)data), (byte)(data >> 8));
            }
            return ~crc;
        }

        private static uint UpdateCrc(uint crc, byte data)
        {
            crc ^= (uint)data << 24;
            for (var i = 0; i < 8; ++i)
            {
                crc = crc << 1 ^ ((crc >> 31) != 0 ? 0x04c11db7u : 0);
            }
            return crc;
        }

        // Nothing changes when the file has an error
        private void ReadRows(string path)
        {
            var loaded = new Dictionary<uint, uint>();
            var number = 0;
            foreach (var line in File.ReadLines(path))
            {
                ++number;
                var words = line.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0)
                {
                    continue;
                }
                var ecc = words.Length == 3 && words[1].Equals("ecc", StringComparison.OrdinalIgnoreCase);
                if ((words.Length != 2 && !ecc) || !TryParse(words[0], out var row) || !TryParse(words[words.Length - 1], out var value)
                    || row >= NumberOfRows || value > (ecc ? ushort.MaxValue : RowMask))
                {
                    throw new RecoverableException($"{path}, line {number}: expected \"row value\" or \"row ecc value\", got \"{line}\"");
                }
                loaded[row] = ecc ? OtpEcc.Encode((ushort)value) : value;
            }
            foreach (var pair in loaded)
            {
                rows[pair.Key] = pair.Value;
            }
        }

        private static bool TryParse(string text, out uint value)
        {
            return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? uint.TryParse(text.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
                : uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private void WriteRows(string path)
        {
            File.WriteAllLines(path, new[] { "# OTP of RP2350: row, 24 bits" }
                .Concat(Enumerable.Range(0, NumberOfRows).Where(row => rows[row] != 0).Select(row => $"0x{row:x3} 0x{rows[row]:x6}")));
        }

        private void SavePersistentFile()
        {
            if (persistentFile == null)
            {
                return;
            }
            try
            {
                WriteRows(persistentFile);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                this.Log(LogLevel.Error, "OTP can not be saved to {0}: {1}", persistentFile, e.Message);
            }
        }

        private static void CheckRow(uint row)
        {
            if (row >= NumberOfRows)
            {
                throw new RecoverableException($"OTP has {NumberOfRows} rows");
            }
        }

        private IFlagRegisterField userInterface;
        private IValueRegisterField interruptEnable;
        private IValueRegisterField interruptForce;

        private uint interrupts;
        private uint sbpiInstruction;
        private uint sbpiStatus;
        private uint critical;
        private uint keyValid;
        private uint debugEnable;
        private uint debugEnableLock;
        private uint architecture;
        private bool oscillatorSeen;
        private bool bootdisNow;
        private bool bootdisNext;
        private bool rma;

        private readonly string persistentFile;
        private readonly uint[] rows = new uint[NumberOfRows];
        // SEC in bits 1:0, NSEC in 3:2
        private readonly uint[] softLocks = new uint[NumberOfPages];
        // LOCK0 of each page: KEY_W, KEY_R, NO_KEY_STATE
        private readonly uint[] keyLocks = new uint[NumberOfPages];
        private readonly uint[] keys = new uint[NumberOfKeys * KeyWords];
        private readonly uint[] enteredKey = new uint[KeyWords];
        private readonly uint[] sbpiWriteData = new uint[SbpiDataWords];
        private readonly uint[] sbpiReadData = new uint[SbpiDataWords];
        private readonly byte[] dap = new byte[64];
        private readonly byte[] pmc = new byte[64];
        private readonly object sync = new object();

        private const ulong DefaultChipId = 0x2350a4c123456789;
        private const ulong DefaultRandIdLow = 0x0123456789abcdef;
        private const ulong DefaultRandIdHigh = 0xfedcba9876543210;

        private const ulong MirrorSize = 0x4000;
        private const ulong DataOffset = 0x10000;
        private const ulong DataSize = 0x10000;
        private const long RawWindow = 0x4000;
        private const long GuardedWindow = 0x8000;

        private const int NumberOfRows = 4096;
        private const int NumberOfPages = 64;
        private const int RowsPerPage = 64;
        private const int RowBits = 24;
        private const uint RowMask = 0xffffff;

        private const int ChipIdRow = 0x000;
        private const int RandIdRow = 0x004;
        private const int RoscCalibRow = 0x010;
        private const int LposcCalibRow = 0x011;
        private const int NumGpiosRow = 0x018;
        private const int InfoCrcRow = 0x036;
        private const int Crit0Row = 0x038;
        private const int Crit1Row = 0x040;
        private const int FirstKeyRow = 0xf48;
        private const int FirstKeyValidRow = 0xf79;
        private const int FirstLockRow = 0xf80;
        private const int NumberOfKeys = 6;
        private const int RowsPerKey = 8;
        private const int KeyWords = 4;
        private const int KeyPage = 61;
        private const int FirstRmaPage = 3;

        private const uint ReadWrite = 0;
        private const uint ReadOnly = 1;
        private const uint Inaccessible = 2;

        private const int SbpiDataWords = 4;
        private const uint SbpiExecute = 1u << 30;
        private const uint SbpiReadValid = 1u << 0;
        private const uint SbpiDone = 1u << 4;
        private const uint SbpiStatusClearable = 0x111;
        // FLAG and MISO after a reset (measured)
        private const uint SbpiIdle = 0x00801000;
        private const uint SbpiTargetDap = 0x02;
        private const uint SbpiTargetPmc = 0x3a;
        private const uint PmcStart = 0x01;
        private const uint PmcStop = 0x02;
        private const uint PmcStatus = 0x3f;
        private const int DapDataLow = 0x00;
        private const int DapDataMiddle = 0x01;
        private const int DapDataHigh = 0x20;
        private const int DapAddressLow = 0x3c;
        private const int DapAddressHigh = 0x3d;

        // PSM_STATE, BOOT_DONE and PSM_DONE (measured)
        private const uint DbgIdle = 0xf3;
        private const uint DebugFeatures = 0x10f;
        private const uint ClearableInterrupts = 0x1e;

        private const long SbpiInstr = 0x100;
        private const long SbpiWdata0 = 0x104;
        private const long SbpiRdata0 = 0x114;
        private const long SbpiStatus = 0x124;
        private const long Usr = 0x128;
        private const long Dbg = 0x12c;
        private const long UnnamedRegister = 0x130;
        private const long Bist = 0x134;
        private const long CrtKeyW0 = 0x138;
        private const long Critical = 0x148;
        private const long KeyValid = 0x14c;
        private const long Debugen = 0x150;
        private const long DebugenLock = 0x154;
        private const long Archsel = 0x158;
        private const long ArchselStatus = 0x15c;
        private const long Bootdis = 0x160;
        private const long Intr = 0x164;
        private const long Inte = 0x168;
        private const long Intf = 0x16c;
        private const long Ints = 0x170;
        private const long Identification = 0x174;

        private enum Interrupt
        {
            ProgramFail = 1,
            DataWithoutDctrl = 2,
            SecureReadFail = 3,
            NonSecureReadFail = 4
        }
    }
}
