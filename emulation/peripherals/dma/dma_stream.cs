/**
 * dma_stream.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;

namespace Antmicro.Renode.Peripherals.DMA
{
  // A DMA that can move many words between memory and a FIFO at once, for devices that simulate many cycles in one call.
  // The device decides in which cycle a word is moved, so it works like single transfers paced by DREQ
  public interface IDmaWithStreams
  {
    // Before an access to the registers and before a start of any channel. The device has to move the words of the past cycles now,
    // otherwise the software sees an old state or a word is moved before the channel was started
    event Action Accessing;

    // Bit n: a running channel waits for DREQ n. Other requests have no effect
    ulong AwaitedRequests { get; }

    // Running channel that moves words between memory and the FIFO at this address, null if the transfers have to be done one by one
    IDmaStream FindStream(int dreq, ulong fifoAddress, bool toFifo);
  }

  public interface IDmaStream
  {
    // Changes when software writes to the channel, the words taken before are not valid any more
    int Version { get; }

    // Returns the number of words that may be moved. For a stream to the FIFO they are read from the memory.
    // The last word of the transfer is never included: it has to be requested by DREQ, because it ends the transfer
    int Begin(Span<uint> words, out int version);

    // Moves the channel by the number of words really moved. For a stream from the FIFO they are written to the memory
    void Finish(ReadOnlySpan<uint> words, int version);
  }

  // Sees the transfers of the DMA after they were done, for the performance counters of the bus
  public interface IDmaTransferObserver
  {
    // count transfers, each of them reads one unit from source and writes it to destination. The steps are the distances of the
    // addresses of the next one in bytes
    void OnTransfers(uint source, uint sourceStep, uint destination, uint destinationStep, uint count);
  }
}
