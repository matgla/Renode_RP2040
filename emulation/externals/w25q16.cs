/**
 * rp2040_xip_ssi.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Based on Antmicro GenericSpiFlash licensed as:
//
// Copyright (c) 2010-2024 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//

using Antmicro.Renode.Core;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Utilities;
using Antmicro.Renode.Peripherals.SPI.NORFlash;
using System;

using Range = Antmicro.Renode.Core.Range;
using System.Collections.Generic;

namespace Antmicro.Renode.Peripherals.SPI
{

    public class W25QXX : ISPIPeripheral, IGPIOReceiver
    {
        // uniqueId is sent with the highest byte first. 0 selects the default, which has the capacity
        // byte of the JEDEC ID as the last one.
        public W25QXX(MappedMemory underlyingMemory, ulong uniqueId = 0)
        {
            if (!Misc.IsPowerOfTwo((ulong)underlyingMemory.Size))
            {
                throw new ConstructionException("W25QXX underlaying memory size must be power of 2");
            }
            this.underlyingMemory = underlyingMemory;

            // JEDEC capacity byte: log2 of the size, 0x15 for 2 MB and 0x16 for 4 MB
            var capacityExponent = 0;
            while ((1 << capacityExponent) < underlyingMemory.Size)
            {
                ++capacityExponent;
            }
            capacityByte = (byte)capacityExponent;

            UniqueId = uniqueId != 0 ? uniqueId : DefaultUniqueId | capacityByte;
            sfdp = CreateSfdp(underlyingMemory.Size);

            Reset();
        }

        public void EraseBytesInRange(Range range)
        {
            var sector = new byte[range.Size];
            for (ulong i = 0; i < range.Size; ++i)
            {
                sector[i] = EmptyByte;
            }
            underlyingMemory.WriteBytes((long)range.StartAddress, sector);
        }

        private void EraseChip()
        {
            if (!writeEnable)
            {
                this.Log(LogLevel.Error, "Write disabled, can't erase chip");
                return;
            }
            if(lockedRange.HasValue)
            {
                this.Log(LogLevel.Error, "Can't erase chip with locked sectors");
                return;
            }
            // Erased flash reads 0xff, not 0
            EraseBytesInRange(new Range(0, (ulong)underlyingMemory.Size));
        }

        public void EraseSector(int sectorSize)
        {
            var position = currentOperation.ExecutionAddress - currentOperation.ExecutionAddress % sectorSize;
            var sector = new Range((uint)position, (uint)sectorSize);
            this.Log(LogLevel.Noisy, "Erasing sector at address: 0x{0:X}, with size: {1}", position, sectorSize);
            List<Range> sectorsToErase = new List<Range>() { sector }; 
            if (lockedRange.HasValue)
            {
                sectorsToErase = sector.Subtract(lockedRange.Value);
            }
            foreach (var s in sectorsToErase)
            {
                EraseBytesInRange(s);
            }
        }

        public void HandleCommandWithoutData()
        {
            switch (currentOperation.Operation)
            {
                case DecodedOperation.OperationType.Erase:
                {
                    if (!writeEnable)
                    {
                        this.Log(LogLevel.Error, "Cannot erase, writing is locked!");
                        return;
                    }

                    switch (currentOperation.EraseSize)
                    {
                        case DecodedOperation.OperationEraseSize.Subsector4K:
                        {
                            EraseSector(4.KB());
                            break;
                        }
                        case DecodedOperation.OperationEraseSize.Subsector32K:
                        {
                            EraseSector(32.KB());
                            break;
                        }
                        case DecodedOperation.OperationEraseSize.Sector:
                        {
                            EraseSector(64.KB());
                            break;
                        }
                        case DecodedOperation.OperationEraseSize.Die:
                        {
                            EraseChip();
                            break;
                        }
                        default:
                        {
                            this.Log(LogLevel.Error, "Unknown erase operation");
                            break;
                        }
                    }
                    break;
                }
            }
        }

        public virtual byte Transmit(byte data)
        {
            commandStarted = true;
            this.Log(LogLevel.Noisy, "Transmitting data 0x{0:X}, current state: {1}", data, currentOperation.State);
            switch (currentOperation.State)
            {
                case DecodedOperation.OperationState.RecognizeOperation:
                    RecognizeOperation(data);
                    break;
                case DecodedOperation.OperationState.AccumulateCommandAddressBytes:
                    if (currentOperation.TryAccumulateAddress(data))
                    {
                        currentOperation.State = DecodedOperation.OperationState.HandleCommand;
                    }
                    break;
                case DecodedOperation.OperationState.AccumulateNoDataCommandAddressBytes:
                    if (currentOperation.TryAccumulateAddress(data))
                    {
                        currentOperation.State = DecodedOperation.OperationState.HandleNoDataCommand;
                        HandleCommandWithoutData();
                    }
                    break;
                case DecodedOperation.OperationState.HandleCommand:
                    return HandleCommand(data);
            }
            return 0;
        }

        public virtual void FinishTransmission()
        {
            // The chip select can be released twice, by its pin and by the controller
            if (!commandStarted)
            {
                return;
            }
            commandStarted = false;
            switch (currentOperation.State)
            {
                case DecodedOperation.OperationState.AccumulateCommandAddressBytes:
                case DecodedOperation.OperationState.AccumulateNoDataCommandAddressBytes:
                    this.Log(LogLevel.Warning, "Transmission finished in unexpected state: {0}", currentOperation.State);
                    break;
            }

            switch (currentOperation.Operation)
            {
                case DecodedOperation.OperationType.Program:
                case DecodedOperation.OperationType.Erase:
                    writeEnable = false;
                    break;
                case DecodedOperation.OperationType.WriteRegister:
                    WriteStatusRegisters();
                    writeEnable = false;
                    break;
            }
            // 0x50 is valid only for the command that follows it
            volatileWriteEnable = currentOperation.Operation == DecodedOperation.OperationType.None && volatileWriteRequested;
            volatileWriteRequested = false;
            currentOperation.State = DecodedOperation.OperationState.RecognizeOperation;
            currentOperation =  default(DecodedOperation);
        }

        protected int GetDummyBytes(Command command)
        {
            switch (command)
            {
                case Command.ReleasePowerDown: return 3;
                case Command.ReadUniqueId: return 4;
                case Command.FastRead: return 1;
                case Command.ReadSFDPRegister: return 1;
                case Command.ReadSecurityRegister: return 1;
                case Command.FastReadDualOutput: return 1;
                case Command.FastReadDualIO: return 1;
                case Command.ManufacturerIdDualId: return 1;
                case Command.FastReadQuadOutput: return 2;
                case Command.ManufacturerIdQuadIO: return 3;
                case Command.FastReadQuadIO: return 3;
                case Command.SetBurstWithWrap: return 3;
            }
            return 0;
        }

        private void RecognizeOperation(byte operation)
        {
            currentOperation.Operation = DecodedOperation.OperationType.None;
            currentOperation.State = DecodedOperation.OperationState.HandleCommand;
            currentOperation.DummyBytesRemaining = GetDummyBytes((Command)operation);

            if (continuousReadMode.HasValue && continuousReadMode.Value)
            {
                currentOperation.DummyBytesRemaining = originalCommandDummyBytes;
                currentOperation.Operation = DecodedOperation.OperationType.ReadFast;
                currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                currentOperation.AddressLength = 3;
                // determine if still in continuous mode after address completion
                continuousReadMode = false;
                currentOperation.TryAccumulateAddress(operation);
                return;
            }
            switch ((Command)operation)
            {
                case Command.JEDECId:
                    identification = Identification.Jedec;
                    currentOperation.Operation = DecodedOperation.OperationType.ReadID;
                    break;
                case Command.ReadUniqueId:
                    identification = Identification.UniqueId;
                    currentOperation.Operation = DecodedOperation.OperationType.ReadID;
                    break;
                case Command.ReleasePowerDown:
                    identification = Identification.Device;
                    currentOperation.Operation = DecodedOperation.OperationType.ReadID;
                    break;
                case Command.ManufacturerId:
                    identification = Identification.ManufacturerAndDevice;
                    currentOperation.Operation = DecodedOperation.OperationType.ReadID;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                    currentOperation.AddressLength = 3;
                    break;
                case Command.ReadSFDPRegister:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadSerialFlashDiscoveryParameter;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                    currentOperation.AddressLength = 3;
                    break;
                case Command.ReadData:
                case Command.FastRead:
                case Command.FastReadDualOutput:
                case Command.FastReadQuadOutput:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadFast;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                    currentOperation.AddressLength = 3;
                    break;
                case Command.FastReadQuadIO:
                case Command.FastReadDualIO:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadFast;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                    currentOperation.AddressLength = 3;
                    continuousReadMode = false;
                    break;
                case Command.PageProgram:
                    currentOperation.Operation = DecodedOperation.OperationType.Program;
                    currentOperation.AddressLength = 3;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateCommandAddressBytes;
                    break;
                case Command.WriteEnable:
                    writeEnable = true;
                    return;
                case Command.VolatileSRWriteEnable:
                    volatileWriteRequested = true;
                    return;
                case Command.WriteDisable:
                    writeEnable = false;
                    return;
                case Command.SectorErase4K:
                    currentOperation.Operation = DecodedOperation.OperationType.Erase;
                    currentOperation.EraseSize = DecodedOperation.OperationEraseSize.Subsector4K;
                    currentOperation.AddressLength = 3;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateNoDataCommandAddressBytes;
                    break;
                case Command.BlockErase32K:
                    currentOperation.Operation = DecodedOperation.OperationType.Erase;
                    currentOperation.EraseSize = DecodedOperation.OperationEraseSize.Subsector32K;
                    currentOperation.AddressLength = 3;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateNoDataCommandAddressBytes;
                    break;
                case Command.BlockErase64K:
                    currentOperation.Operation = DecodedOperation.OperationType.Erase;
                    currentOperation.EraseSize = DecodedOperation.OperationEraseSize.Sector;
                    currentOperation.AddressLength = 3;
                    currentOperation.State = DecodedOperation.OperationState.AccumulateNoDataCommandAddressBytes;
                    break;
                case Command.BulkErase:
                case Command.ChipErase:
                    EraseChip();
                    break;
                case Command.ReadStatusRegister1:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadRegister;
                    currentOperation.Register = (uint)Register.Status1;
                    break;
                case Command.ReadStatusRegister2:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadRegister;
                    currentOperation.Register = (uint)Register.Status2;
                    break;
                case Command.ReadStatusRegister3:
                    currentOperation.Operation = DecodedOperation.OperationType.ReadRegister;
                    currentOperation.Register = (uint)Register.Status3;
                    break;
                case Command.WriteStatusRegister1:
                    currentOperation.Operation = DecodedOperation.OperationType.WriteRegister;
                    currentOperation.Register = (uint)Register.Status1;
                    break;
                case Command.WriteStatusRegister2:
                    currentOperation.Operation = DecodedOperation.OperationType.WriteRegister;
                    currentOperation.Register = (uint)Register.Status2;
                    break;
                case Command.WriteStatusRegister3:
                    currentOperation.Operation = DecodedOperation.OperationType.WriteRegister;
                    currentOperation.Register = (uint)Register.Status3;
                    break;

                case (Command)0xff:
                case (Command)0xf5:
                    // Exit sequence of XIP and QPI, a no-operation in SPI mode: ignore
                    // silently, the next byte is a command again
                    currentOperation.State = DecodedOperation.OperationState.RecognizeOperation;
                    return;

                default:
                    this.Log(LogLevel.Warning, "Unhandled operation: 0x{0:X}", operation);
                    return;
            }
            this.Log(LogLevel.Noisy, "Decoded operation: {0}, write enabled: {1}", currentOperation.Operation, writeEnable);
        }

        protected virtual byte ReadFromMemory()
        {
            var position = currentOperation.ExecutionAddress + currentOperation.CommandBytesHandled;
            if (position >= underlyingMemory.Size)
            {
                this.Log(LogLevel.Error, "Reading from address 0x{0:X} exceedes its size", position);
                return 0;
            }
            return underlyingMemory.ReadByte(position);
        }

        protected bool TryVerifyWriteToMemory(out long position)
        {
            position = currentOperation.ExecutionAddress + currentOperation.CommandBytesHandled;
            if (position >= underlyingMemory.Size)
            {
                this.Log(LogLevel.Error, "Writing to address 0x{0:X} exceedes its size", position);
                return false;
            }
            if (lockedRange.HasValue && lockedRange.Value.Contains(position))
            {
                this.Log(LogLevel.Error, "Writing to address 0x{0:X} is in locked range", position);
                return false;
            }
            return true;
        }
        protected virtual byte WriteMemory(byte data)
        {
            if (!writeEnable)
            {
                this.Log(LogLevel.Error, "Can't write, writing is disabled");
                return 0;
            }
            if (!TryVerifyWriteToMemory(out var position))
            {
                return 0;
            }

            underlyingMemory.WriteByte(position, data);
            return data;
        }

        protected virtual byte HandleCommand(byte data)
        {
            if (currentOperation.DummyBytesRemaining > 0)
            {
                currentOperation.DummyBytesRemaining--;
                if (continuousReadMode.HasValue && continuousReadMode.Value == false)
                {
                    if (((data >> 4) & 0x3) == 0b10)
                    {
                        this.Log(LogLevel.Noisy, "Continuous read mode enabled");
                        originalCommandDummyBytes = currentOperation.DummyBytesRemaining + 1;
                        continuousReadMode = true;
                        return 0;
                    }
                    else
                    {
                        continuousReadMode = null;
                    }
                }
                this.Log(LogLevel.Noisy, "Consuming dummy bytes in 0x{0:x}, left: {1}", currentOperation.Operation, currentOperation.DummyBytesRemaining);
                return 0;
            }

            byte result = 0;
            switch (currentOperation.Operation)
            {
                case DecodedOperation.OperationType.Read:
                case DecodedOperation.OperationType.ReadFast:
                    result = ReadFromMemory();
                    break;
                case DecodedOperation.OperationType.ReadID:
                    result = ReadIdentification(currentOperation.CommandBytesHandled);
                    break;
                case DecodedOperation.OperationType.ReadRegister:
                    result = ReadStatusRegister((Register)currentOperation.Register);
                    break;
                case DecodedOperation.OperationType.ReadSerialFlashDiscoveryParameter:
                    var sfdpAddress = currentOperation.ExecutionAddress + currentOperation.CommandBytesHandled;
                    result = sfdpAddress < sfdp.Length ? sfdp[sfdpAddress] : EmptyByte;
                    break;
                case DecodedOperation.OperationType.WriteRegister:
                    // Registers change at the end of the command
                    if (currentOperation.CommandBytesHandled < statusWrite.Length)
                    {
                        statusWrite[currentOperation.CommandBytesHandled] = data;
                    }
                    break;
                case DecodedOperation.OperationType.Program:
                    WriteMemory(data);
                    result = data;
                    break;
                default:
                    this.Log(LogLevel.Warning, "Unhandled operation while processing byte: 0x{0:X}", (byte)currentOperation.Operation);
                    break;
            }
            currentOperation.CommandBytesHandled++;
            this.Log(LogLevel.Noisy, "Handled command: 0x{0:x}, readed: 0x{1:x}", currentOperation.Operation, result);
            return result;
        }

        private byte ReadIdentification(int index)
        {
            var deviceId = (byte)(capacityByte - 1);
            switch (identification)
            {
                case Identification.UniqueId:
                    // The ID starts again after its last byte
                    return (byte)(UniqueId >> (56 - 8 * (index % 8)));
                case Identification.Device:
                    return deviceId;
                case Identification.ManufacturerAndDevice:
                    // The bytes alternate, the address selects the first one
                    return ((currentOperation.ExecutionAddress + index) & 1) == 0 ? manufacturerId : deviceId;
                default:
                    switch (index)
                    {
                        case 0: return manufacturerId;
                        case 1: return memoryType;
                        case 2: return capacityByte;
                        default: return 0;
                    }
            }
        }

        private byte ReadStatusRegister(Register register)
        {
            switch (register)
            {
                case Register.Status1:
                    // BUSY is always 0, erase and program take no time
                    return (byte)(status1 | (writeEnable ? WriteEnableLatch : 0));
                case Register.Status2:
                    return status2;
                default:
                    return status3;
            }
        }

        private void WriteStatusRegisters()
        {
            var count = currentOperation.CommandBytesHandled;
            if (count == 0)
            {
                return;
            }
            if (!writeEnable && !volatileWriteEnable)
            {
                this.Log(LogLevel.Warning, "Write of a status register without write enable is ignored");
                return;
            }
            switch ((Register)currentOperation.Register)
            {
                case Register.Status1:
                    status1 = (byte)(statusWrite[0] & Status1Writable);
                    // The second byte belongs to register 2, boot2 of RP2040 sets QE so
                    if (count > 1)
                    {
                        status2 = (byte)(statusWrite[1] & Status2Writable);
                    }
                    break;
                case Register.Status2:
                    status2 = (byte)(statusWrite[0] & Status2Writable);
                    break;
                case Register.Status3:
                    status3 = (byte)(statusWrite[0] & Status3Writable);
                    break;
            }
        }

        // The table of a W25Q128JV, read with tests/hardware/id_questions. Only the density is changed
        // for other capacities, the chips of other sizes have more differences.
        private static byte[] CreateSfdp(long size)
        {
            var table = new byte[256];
            for (var i = 0; i < table.Length; ++i)
            {
                table[i] = EmptyByte;
            }
            // "SFDP", revision 1.5, one parameter header: 16 words at 0x80
            new byte[]
            {
                0x53, 0x46, 0x44, 0x50, 0x05, 0x01, 0x00, 0xff,
                0x00, 0x05, 0x01, 0x10, 0x80, 0x00, 0x00, 0xff
            }.CopyTo(table, 0);
            var parameters = new uint[]
            {
                0xfff920e5, (uint)(size * 8 - 1), 0x6b08eb44, 0xbb423b08,
                0xfffffffe, 0x0000ffff, 0xeb40ffff, 0x520f200c,
                0x0000d810, 0x00a60236, 0xc914ea82, 0x337663e9,
                0x757a757a, 0x5cd5a2f7, 0xff4df719, 0x80f830e9
            };
            for (var i = 0; i < parameters.Length; ++i)
            {
                for (var n = 0; n < 4; ++n)
                {
                    table[0x80 + 4 * i + n] = (byte)(parameters[i] >> (8 * n));
                }
            }
            return table;
        }

        public void OnGPIO(int number, bool value)
        {
            if (number == 0 && value)
            {
                this.Log(LogLevel.Noisy, "CS# deasserted");
                FinishTransmission();
            }
        }

        // The status registers stay: a reset of the microcontroller does not reach the flash
        public void Reset()
        {
            currentOperation = default(DecodedOperation);
            writeEnable = false;
            volatileWriteEnable = false;
            volatileWriteRequested = false;
            commandStarted = false;
            continuousReadMode = null;
            originalCommandDummyBytes = 0;
        }
        public MappedMemory UnderlyingMemory => underlyingMemory;

        public ulong UniqueId { get; set; }

        protected DecodedOperation currentOperation;
        protected readonly MappedMemory underlyingMemory;

        protected enum Command : byte
        {
            WriteEnable = 0x06,
            VolatileSRWriteEnable = 0x50,
            WriteDisable = 0x04,
            ReleasePowerDown = 0xab,
            ManufacturerId = 0x90,
            JEDECId = 0x9f,
            ReadUniqueId = 0x4b,
            ReadData = 0x03,
            FastRead = 0x0b,
            PageProgram = 0x02,
            SectorErase4K = 0x20,
            BlockErase32K = 0x52,
            BlockErase64K = 0xd8,
            ChipErase = 0xc7,
            BulkErase = 0x60,
            ReadStatusRegister1 = 0x05,
            WriteStatusRegister1 = 0x01,
            ReadStatusRegister2 = 0x35,
            WriteStatusRegister2 = 0x31,
            ReadStatusRegister3 = 0x15,
            WriteStatusRegister3 = 0x11,
            ReadSFDPRegister = 0x5a,
            EraseSecurityRegister = 0x44,
            ProgramSecurityRegister = 0x42,
            ReadSecurityRegister = 0x48,
            GlobalBlockLock = 0x7e,
            GlobalBlockUnlock = 0x98,
            ReadBlockLock = 0x3d,
            IndividualBlockLock = 0x36,
            IndividualBlockUnlock = 0x39,
            EraseProgramSuspend = 0x75,
            EraseProgramResume = 0x7a,
            PowerDown = 0xb9,
            EnableReset = 0x66,
            ResetDevice = 0x99,
            FastReadDualOutput = 0x3b,
            FastReadDualIO = 0xbb,
            ManufacturerIdDualId = 0x92,
            QuadInputPageProgram = 0x32,
            FastReadQuadOutput = 0x6b,
            ManufacturerIdQuadIO = 0x94,
            FastReadQuadIO = 0xeb,
            SetBurstWithWrap = 0x77
        }

        private enum Register : uint
        {
            Status1 = 1,
            Status2,
            Status3
        }

        private enum Identification
        {
            Jedec,
            UniqueId,
            Device,
            ManufacturerAndDevice
        }

        private bool commandStarted;
        private bool writeEnable;
        private bool volatileWriteRequested;
        private bool volatileWriteEnable;
        // Values after the factory, measured on a W25Q128JV: QE is set
        private byte status1;
        private byte status2 = 0x02;
        private byte status3 = 0x60;
        private readonly byte[] statusWrite = new byte[2];
        private readonly byte[] sfdp;
        private Identification identification;
        private bool? continuousReadMode;
        private int originalCommandDummyBytes;
        protected Range? lockedRange;

        private const byte manufacturerId = 0xEF;
        private const byte memoryType = 0x40;
        private const byte EmptyByte = 0xff;
        private const ulong DefaultUniqueId = 0xe661a4c123456700;
        private const byte WriteEnableLatch = 0x02;
        // SRP, SEC, TB, BP2-0
        private const byte Status1Writable = 0xfc;
        // CMP, LB3-1, QE, SRL
        private const byte Status2Writable = 0x7b;
        // DRV1-0, WPS
        private const byte Status3Writable = 0x64;
        private readonly byte capacityByte;
    }

}
