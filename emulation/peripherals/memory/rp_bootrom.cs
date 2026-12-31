/**
 * rp_bootrom.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Memory
{
    // Bootrom of both chips. Hardware ignores writes to it. Here the cores write to mapped memory
    // directly, so a write can not be dropped. Instead every reset restores the image that was in
    // the memory when Protect was called (loadBootrom does it).
    //
    // The bootrom of RP2350 writes through a null pointer on purpose in BOOTSEL. Without the
    // image being restored the next boot uses a damaged table of functions.
    public class RpBootrom : IBytePeripheral, IWordPeripheral, IDoubleWordPeripheral, IMultibyteWritePeripheral, IMapped, IKnownSize, IDisposable
    {
        public RpBootrom(IMachine machine, long size)
        {
            memory = new MappedMemory(machine, size);
        }

        public void Protect()
        {
            image = memory.ReadBytes(0, (int)Size);
        }

        public void Reset()
        {
            if (image != null)
            {
                memory.WriteBytes(0, image);
            }
        }

        public void Dispose()
        {
            memory.Dispose();
        }

        public byte ReadByte(long offset) => memory.ReadByte(offset);
        public void WriteByte(long offset, byte value) => memory.WriteByte(offset, value);
        public ushort ReadWord(long offset) => memory.ReadWord(offset);
        public void WriteWord(long offset, ushort value) => memory.WriteWord(offset, value);
        public uint ReadDoubleWord(long offset) => memory.ReadDoubleWord(offset);
        public void WriteDoubleWord(long offset, uint value) => memory.WriteDoubleWord(offset, value);

        public byte[] ReadBytes(long offset, int count, IPeripheral context = null)
        {
            return memory.ReadBytes(offset, count, context);
        }

        public void WriteBytes(long offset, byte[] array, int startingIndex, int count, IPeripheral context = null)
        {
            memory.WriteBytes(offset, array, startingIndex, count, context);
        }

        public IEnumerable<IMappedSegment> MappedSegments => memory.MappedSegments;

        public long Size => memory.Size;

        private readonly MappedMemory memory;
        private byte[] image;
    }
}
