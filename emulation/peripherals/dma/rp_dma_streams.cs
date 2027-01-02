/**
 * rp_dma_streams.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using System.Runtime.InteropServices;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.DMA
{
    // Connects RpDma with the clocks and with devices that move many words at once, see dma_stream.cs
    public class RpStreamingDma : RpDma, IDmaWithStreams
    {
        public RpStreamingDma(IMachine machine, ulong address, IRPClocks clocks, Chip chip = Chip.RP2040) : base(machine, address, chip)
        {
            streams = channels.Select(x => new Stream(this, x)).ToArray();
            Frequency = (long)clocks.SystemClockFrequency;
            clocks.OnSystemClockChange(frequency => Frequency = frequency);
        }

        public IDmaStream FindStream(int dreq, ulong fifoAddress, bool toFifo)
        {
            lock(sync)
            {
                Channel found = null;
                for(var mask = busyMask; mask != 0; mask &= mask - 1)
                {
                    var channel = channels[LowestBit(mask)];
                    if(!IsWaiting(channel) || channel.Request != dreq)
                    {
                        continue;
                    }
                    if(found != null)
                    {
                        return null; // They take turns
                    }
                    found = channel;
                }
                if(found == null)
                {
                    return null;
                }
                var stream = streams[found.Index];
                return stream.Prepare(fifoAddress, toFifo) ? stream : null;
            }
        }

        public ulong AwaitedRequests
        {
            get
            {
                lock(sync)
                {
                    var requests = 0UL;
                    for(var mask = busyMask; mask != 0; mask &= mask - 1)
                    {
                        var channel = channels[LowestBit(mask)];
                        if(IsWaiting(channel))
                        {
                            requests |= 1UL << (int)channel.Request;
                        }
                    }
                    return requests;
                }
            }
        }

        public event Action Accessing;

        protected override void Synchronize()
        {
            Accessing?.Invoke();
        }

        private static bool IsWaiting(Channel channel) => channel.Busy && !channel.Draining && channel.Enabled && channel.Request < FirstTimerRequest;

        private readonly Stream[] streams;

        private class Stream : IDmaStream
        {
            public Stream(RpStreamingDma dma, Channel channel)
            {
                this.dma = dma;
                this.channel = channel;
            }

            // Called with the lock
            public bool Prepare(ulong fifoAddress, bool toFifo)
            {
                this.toFifo = toFifo;
                dma.GetTransfer(channel, out size, out readStep, out writeStep, out readRing, out writeRing, out var swap);
                var fifo = toFifo ? channel.WriteAddress : channel.ReadAddress;
                var memory = toFifo ? channel.ReadAddress : channel.WriteAddress;
                if(fifo != fifoAddress || (toFifo ? writeStep : readStep) != 0 || (memory & (size - 1)) != 0 || swap || dma.IsSniffed(channel))
                {
                    return false;
                }
                dma.Resolve(ref region, memory);
                return region.Kind == RegionKind.Memory;
            }

            public int Begin(Span<uint> words, out int version)
            {
                lock(dma.sync)
                {
                    version = channel.Version;
                    if(!IsWaiting(channel))
                    {
                        return 0;
                    }
                    // The last word stays for the request
                    var count = (int)Math.Min((uint)words.Length, dma.GetRemaining(channel) - 1);
                    var address = toFifo ? channel.ReadAddress : channel.WriteAddress;
                    var done = 0;
                    while(done < count)
                    {
                        var block = GetBlock(address, count - done);
                        if(block == 0)
                        {
                            break;
                        }
                        if(toFifo)
                        {
                            Read(address, words.Slice(done, block));
                        }
                        address = Advance(address, Step * (uint)block, Ring);
                        done += block;
                    }
                    return done;
                }
            }

            public void Finish(ReadOnlySpan<uint> words, int version)
            {
                lock(dma.sync)
                {
                    if(version != channel.Version || words.Length == 0)
                    {
                        return;
                    }
                    if(!toFifo)
                    {
                        var address = channel.WriteAddress;
                        for(var done = 0; done < words.Length;)
                        {
                            // Begin has checked the addresses
                            var block = Math.Max(1, GetBlock(address, words.Length - done));
                            Write(address, words.Slice(done, block));
                            address = Advance(address, Step * (uint)block, Ring);
                            done += block;
                        }
                    }
                    var observer = dma.TransferObserver;
                    if(observer != null)
                    {
                        var (source, destination) = (channel.ReadAddress, channel.WriteAddress);
                        for(var i = 0; i < words.Length; i++)
                        {
                            observer.OnTransfers(source, 0, destination, 0, 1);
                            source = Advance(source, readStep, readRing);
                            destination = Advance(destination, writeStep, writeRing);
                        }
                    }
                    dma.Skip(channel, (uint)words.Length, readStep, writeStep, readRing, writeRing);
                    dma.Handshake(channel); // The requests of these words are used
                }
            }

            public int Version => channel.Version;

            // Words with ascending addresses up to the end of the ring or of the memory, they are moved with one bus access.
            // 1 if the address doesn't change or goes down, 0 outside of the memory
            private int GetBlock(uint address, int limit)
            {
                if(address < region.Start || address >= region.End)
                {
                    return 0;
                }
                return Step != size ? 1 : (int)Math.Min((ulong)limit, GetContiguous(address, Ring, region) / size);
            }

            private void Read(uint address, Span<uint> words)
            {
                var length = words.Length * (int)size;
                dma.bus.ReadBytes(address, length, GetBuffer(length), 0);
                var bytes = new ReadOnlySpan<byte>(buffer, 0, length);
                switch(size)
                {
                case 1:
                    // The value is on all byte lanes
                    for(var i = 0; i < words.Length; i++)
                    {
                        words[i] = bytes[i] * 0x01010101u;
                    }
                    break;
                case 2:
                    var halves = MemoryMarshal.Cast<byte, ushort>(bytes);
                    for(var i = 0; i < words.Length; i++)
                    {
                        words[i] = halves[i] * 0x00010001u;
                    }
                    break;
                default:
                    bytes.CopyTo(MemoryMarshal.AsBytes(words));
                    break;
                }
            }

            private void Write(uint address, ReadOnlySpan<uint> words)
            {
                var length = words.Length * (int)size;
                var bytes = new Span<byte>(GetBuffer(length), 0, length);
                switch(size)
                {
                case 1:
                    for(var i = 0; i < words.Length; i++)
                    {
                        bytes[i] = (byte)words[i];
                    }
                    break;
                case 2:
                    var halves = MemoryMarshal.Cast<byte, ushort>(bytes);
                    for(var i = 0; i < words.Length; i++)
                    {
                        halves[i] = (ushort)words[i];
                    }
                    break;
                default:
                    MemoryMarshal.AsBytes(words).CopyTo(bytes);
                    break;
                }
                dma.bus.WriteBytes(buffer, address, 0, length);
            }

            private byte[] GetBuffer(int length)
            {
                if(buffer.Length < length)
                {
                    buffer = new byte[length];
                }
                return buffer;
            }

            private uint Step => toFifo ? readStep : writeStep;
            private uint Ring => toFifo ? readRing : writeRing;

            private byte[] buffer = new byte[1024];
            private uint size;
            private uint readStep;
            private uint writeStep;
            private uint readRing;
            private uint writeRing;
            private bool toFifo;
            private Region region;
            private readonly RpStreamingDma dma;
            private readonly Channel channel;
        }
    }
}
