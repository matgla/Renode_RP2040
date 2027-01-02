/**
 * rp2040_xip_ssi.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Utilities.Collections;
using Antmicro.Renode.Logging;
using Microsoft.Scripting.Utils;
using Antmicro.Renode.Peripherals.DMA;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Xwt;

namespace Antmicro.Renode.Peripherals.SPI
{
  // Slave mode is not yet supported, XIP mode is not implemented since underlaying memory is mapped
  public class RP2040XIPSSI : NullRegistrationPointPeripheralContainer<ISPIPeripheral>, IDoubleWordPeripheral, IKnownSize, IDataRequestSource
  {
    public long Size { get { return 0x1000; } }

    ulong GetBitWidth()
    {
      // standard SPI
      if (frameFormat.Value == 0)
      {
        return 1;
      }
      else if (frameFormat.Value == 1)
      {
        return 2;
      }
      else
      {
        return 4;
      }
    }

    private uint CalculateClockFrequency(ulong systemClockFrequency)
    {
      if (clockDivider.Value == 0)
      {
        return 0;
      }

      // half of frequency due to SSI logic according to datasheet
      // divider may reduce it further
      // SSI transfer is in (1/2/4 - bit per clock) and simulation logic in bytes
      return (uint)(systemClockFrequency / 2 / clockDivider.Value / (8 / GetBitWidth()));
    }

    public RP2040XIPSSI(IMachine machine, ulong address, IGPIOReceiver chipSelect, IRPClocks clocks) : base(machine)
    {
      registers = new DoubleWordRegisterCollection(this);
      receiveBuffer = new CircularBuffer<UInt32>(16);
      transmitBuffer = new CircularBuffer<UInt32>(16);
      machine.GetSystemBus(this).RegisterAliases(this, address);
      IRQ = new GPIO();
      DmaTransmitDreq = new GPIO();
      DmaStreamDreq = new GPIO();
      Connections = new Dictionary<int, IGPIO> { { TransmitRequestLine, DmaTransmitDreq }, { ReceiveRequestLine, DmaStreamDreq } };
      dreqThread = machine.ObtainManagedThread(ProcessDreq, 1);
      clockingThread = machine.ObtainManagedThread(TransferClock, 1);
      dreqThread.Stop();
      clockingThread.Stop();
      this.clocks = clocks;
      this.chipSelect = chipSelect;
      DefineRegisters();

      this.clocks.OnSystemClockChange(_ => { RecalculateFrequencies(); });
      Reset();
    }

    private void RecalculateFrequencies()
    {
      clockingThread.Stop();
      dreqThread.Stop();
      uint frequency = CalculateClockFrequency(clocks.SystemClockFrequency);
      this.Log(LogLevel.Debug, "Changed SSI frequency to: {0}", frequency);
      if (frequency == 0)
      {
        clockingThread.Frequency = 1;
        dreqThread.Frequency = 1;
      }
      else
      {
        clockingThread.Frequency = frequency;
        dreqThread.Frequency = frequency;
      }
      if (ssiEnabled)
      {
        this.Log(LogLevel.Noisy, "Re-enable clocking thread, txDma: {0}", txDmaEnabled);
        clockingThread.Start();
        if (txDmaEnabled)
        {
          dreqThread.Start();
        }
      }
    }

    void ProcessDreq()
    {
      if (GetRequestLevel(TransmitRequestLine) > 0)
      {
        DmaTransmitDreq.Blink();
      }
    }

    // The DMA asks for the level when a request comes and when a channel is started. It doesn't need the lock, see transferLock
    public int GetRequestLevel(int line)
    {
      if (line == ReceiveRequestLine)
      {
        return rxDmaEnabled ? receiveBuffer.Count : 0;
      }
      return txDmaEnabled ? 16 - transmitBuffer.Count : 0;
    }

    public ulong GetRequestTotal(int line)
    {
      return line == ReceiveRequestLine ? totalReceived : totalTransmitted;
    }

    [ConnectionRegion("XOR")]
    public virtual void WriteDoubleWordXor(long offset, uint value)
    {
      registers.Write(offset, registers.Read(offset) ^ value);
    }

    [ConnectionRegion("SET")]
    public virtual void WriteDoubleWordSet(long offset, uint value)
    {
      registers.Write(offset, registers.Read(offset) | value);
    }

    [ConnectionRegion("CLEAR")]
    public virtual void WriteDoubleWordClear(long offset, uint value)
    {
      registers.Write(offset, registers.Read(offset) & (~value));
    }

    [ConnectionRegion("XOR")]
    public virtual uint ReadDoubleWordXor(long offset)
    {
      return registers.Read(offset);
    }

    [ConnectionRegion("SET")]
    public virtual uint ReadDoubleWordSet(long offset)
    {
      return registers.Read(offset);
    }

    [ConnectionRegion("CLEAR")]
    public virtual uint ReadDoubleWordClear(long offset)
    {
      return registers.Read(offset);
    }

    public uint ReadDoubleWord(long offset)
    {
      return registers.Read(offset);
    }

    public void WriteDoubleWord(long offset, uint value)
    {
      registers.Write(offset, value);
    }

    public override void Reset()
    {
      dreqThread.Stop();
      clockingThread.Stop();
      DmaTransmitDreq.Unset();
      DmaStreamDreq.Unset();
      rxDmaEnabled = false;
      txDmaEnabled = false;

      lock (transferLock)
      {
        receiveBuffer.Clear();
        transmitBuffer.Clear();
        ssiEnabled = false;
        latchedInterrupts = 0;
      }
      interruptMask.Value = 0;
      IRQ.Unset();

      slaveEnabled.Value = false;
      numberOfDataFrames.Value = 0;
      dataFrameSize.Value = 0;
      dataFrameSize32.Value = 0;
      controlFrameSize.Value = 0;
      xipCmd.Value = 0;
      instructionLength.Value = 0;
      addressLength.Value = 0;
      tmod.Value = 0;
      waitCycles.Value = 0;
      transmitFifoThreshold.Value = 0;
      receiveFifoThreshold.Value = 0;
      frameFormat.Value = 0;
      transferType.Value = 0;
      clockDivider.Value = 0;
      busy.Value = false;
      addressBytes = 0;
      cyclesToWait = 0;
      framesToTransfer = 0;

      RecalculateFrequencies();
    }

    private bool TryTakeTransmitted(out uint data)
    {
      if (!transmitBuffer.TryDequeue(out data))
      {
        return false;
      }
      ++totalTransmitted;
      return true;
    }

    private ulong PeripheralDataRead()
    {
      ulong result = 0;
      lock (transferLock)
      {
        if (receiveBuffer.TryDequeue(out var value))
        {
          result = value;
        }
        else
        {
          latchedInterrupts |= ReceiveUnderflow;
        }
      }
      UpdateInterrupt();
      return result;
    }

    private int CountOf(CircularBuffer<UInt32> buffer)
    {
      lock (transferLock)
      {
        return buffer.Count;
      }
    }

    private enum State
    {
      Wait,
      Instruction,
      Address,
      WaitCycles,
      Data
    };

    private State state;


    private void PeripheralDataWrite(ulong data)
    {
      bool startClock = false;
      lock (transferLock)
      {
        if (transmitBuffer.Count >= 16)
        {
          latchedInterrupts |= TransmitOverflow;
        }
        else
        {
          transmitBuffer.Enqueue((uint)data);
          startClock = ssiEnabled;
        }
      }
      UpdateInterrupt();
      if (startClock)
      {
        clockingThread.Start();
      }
    }

    void PushToReceiveFifo(uint data)
    {
      if (receiveBuffer.Count < 16)
      {
        receiveBuffer.Enqueue(data);
        ++totalReceived;
      }
      else
      {
        latchedInterrupts |= ReceiveOverflow;
      }
      ++receivedFrames;
    }

    // The first byte is the highest one in both directions, measured on a Pico H. DMA transfers from the FIFO need BSWAP to store words
    // in the order of the flash (4.10.3 of the datasheet)
    uint WriteToDevice(uint data, int bits)
    {
      uint received = 0;
      for (int i = 0; i < bits; i += 8)
      {
        int offset = bits - 8 - i;
        received |= (uint)RegisteredPeripheral.Transmit((byte)(data >> offset)) << offset;
      }
      return received;
    }

    private void WriteDummyCycles(int cycles)
    {
      for (int i = 0; i < cycles; ++i)
      {
        RegisteredPeripheral.Transmit(0x00);
      }
    }

    private void PushReadFramesToReceiveFifo(int frameCount)
    {
      var bitsPerFrame = (int)dataFrameSize32.Value + 1;

      for (int i = 0; i < frameCount; ++i)
      {
        PushToReceiveFifo(WriteToDevice(0, bitsPerFrame));
      }
    }

    int GetWaitCycles()
    {
      // standard SPI
      if (frameFormat.Value == 0)
      {
        return (int)waitCycles.Value;
      }
      else if (frameFormat.Value == 1)
      {
        return (int)waitCycles.Value / 4;
      }
      else
      {
        return (int)waitCycles.Value / 2;
      }
    }
    // Returns false when the clock is not needed anymore
    bool ProcessReceive()
    {
      while (true)
      {
        switch (state)
        {
          case State.Instruction:
            {
              if (!TryTakeTransmitted(out var data))
              {
                return false;
              }

              this.Log(LogLevel.Noisy, "Sending command from FIFO: {0:X}", data);

              if (instructionLength.Value == 0)
              {
                // this is XIP special mode with appending instruction after address, taking from 32-bit address
                // for XIP operations addressing is limited to 32 bits
                int bytes = (int)Math.Ceiling((double)addressLength.Value / 2);

                this.Log(LogLevel.Noisy, "Sending continuation code: {0} and data {1:X}", bytes, data);
                // first byte goes at end
                WriteToDevice(data, bytes * 8);

                cyclesToWait = GetWaitCycles();
                if (cyclesToWait > 0)
                {
                  state = State.WaitCycles;
                  this.Log(LogLevel.Noisy, "Wait cycles are necessary, waiting for: {0}", cyclesToWait);
                }
                else
                {
                  state = State.Data;
                  framesToTransfer = (int)numberOfDataFrames.Value + 1;
                }
                continue;
              }
              int bits = 1 << (int)(1 + instructionLength.Value);
              this.Log(LogLevel.Noisy, "Writing instruction with size: {0}, instru: {1}", bits, instructionLength.Value);
              // this is just instruction, no address bytes yet
              WriteToDevice(data, bits);
              state = State.Address;
              addressBytes = (int)Math.Ceiling((double)addressLength.Value / 2);
              continue;
            }
          case State.Address:
            {
              if (!TryTakeTransmitted(out var data))
              {
                this.Log(LogLevel.Error, "Requested address transmission, but there is no data in FIFO");
                return true;
              }

              this.Log(LogLevel.Noisy, "Transmitting address bytes: {0:X}, size: {1}", data, addressBytes);
              WriteToDevice(data, addressBytes * 8);
              if (waitCycles.Value != 0)
              {
                state = State.WaitCycles;
                cyclesToWait = GetWaitCycles();
                this.Log(LogLevel.Noisy, "Wait cycles are necessary, waiting for: {0}", cyclesToWait);
                continue;
              }
              state = State.Data;
              framesToTransfer = (int)numberOfDataFrames.Value + 1;
              this.Log(LogLevel.Noisy, "Data frames to transfer: {0}", framesToTransfer);
              continue;
            }
          case State.WaitCycles:
            {
              WriteDummyCycles(cyclesToWait);
              state = State.Data;
              framesToTransfer = (int)numberOfDataFrames.Value + 1;
              continue;
            }
          case State.Data:
            {
              if (framesToTransfer <= 0)
              {
                return false;
              }

              this.Log(LogLevel.Noisy, "Transmiting data frames left: {0}", framesToTransfer);

              var freeReceiveSlots = 16 - receiveBuffer.Count;
              if (freeReceiveSlots <= 0)
              {
                return true;
              }

              var framesThisRound = Math.Min(framesToTransfer, freeReceiveSlots);
              PushReadFramesToReceiveFifo(framesThisRound);
              framesToTransfer -= framesThisRound;

              return framesToTransfer > 0;
            }
        }
      }
    }

    void ProcessTransmit()
    {
      if (!TryTakeTransmitted(out var data))
      {
        return;
      }
      busy.Value = true;
      PushToReceiveFifo(WriteToDevice(data, ((int)dataFrameSize32.Value + 8) / 8 * 8));
      busy.Value = false;
    }

    // This is designed to transfer up to 4 bits per clock to reduce overhead
    // It may be not 100% clock accurate with real HW, but should be good enough
    private void TransferClock()
    {
      bool clockNeeded = true;
      int requests;
      lock (transferLock)
      {
        // SSI could be disabled after this tick was scheduled
        if (!ssiEnabled)
        {
          return;
        }
        receivedFrames = 0;
        if (tmod.Value == 0)
        {
          ProcessTransmit();
        }
        else if (tmod.Value == 3)
        {
          clockNeeded = ProcessReceive();
        }
        requests = rxDmaEnabled ? receivedFrames : 0;
      }

      if (!clockNeeded)
      {
        clockingThread.Stop();
      }
      UpdateInterrupt();
      for (int i = 0; i < requests; ++i)
      {
        DmaStreamDreq.Blink();
      }
    }

    // TXE and RXF follow the levels of the FIFOs, the others stay set until their clear register is read (datasheet 4.10.7). The
    // FIFOs are empty while SSI is disabled, no TXE is assumed then, because RISR is 0 after a reset.
    // There is only one master, so MST is never set.
    private ulong RawInterrupts
    {
      get
      {
        lock (transferLock)
        {
          var raw = latchedInterrupts;
          if (ssiEnabled && (ulong)transmitBuffer.Count <= transmitFifoThreshold.Value)
          {
            raw |= TransmitEmpty;
          }
          if ((ulong)receiveBuffer.Count > receiveFifoThreshold.Value)
          {
            raw |= ReceiveFull;
          }
          return raw;
        }
      }
    }

    // Must not be called with transferLock taken
    private void UpdateInterrupt()
    {
      if (interruptMask.Value == 0 && !IRQ.IsSet)
      {
        return;
      }
      // The cores and the clock of SSI change the state on their own threads. Only one of them sets the line, without a lock because
      // of the NVIC, and looks again for changes made in the meantime
      while (true)
      {
        bool level;
        lock (transferLock)
        {
          level = (RawInterrupts & interruptMask.Value) != 0;
          if (interruptChanging || level == IRQ.IsSet)
          {
            return;
          }
          interruptChanging = true;
        }
        IRQ.Set(level);
        lock (transferLock)
        {
          interruptChanging = false;
        }
      }
    }

    private void DefineInterruptClear(Registers register, ulong interrupts)
    {
      register.Define(registers)
        .WithFlag(0, FieldMode.Read, valueProviderCallback: _ =>
        {
          bool wasSet;
          lock (transferLock)
          {
            wasSet = (latchedInterrupts & interrupts) != 0;
            latchedInterrupts &= ~interrupts;
          }
          UpdateInterrupt();
          return wasSet;
        }, name: register.ToString())
        .WithReservedBits(1, 31);
    }

    private void DefineRegisters()
    {
      Registers.CTRLR0.Define(registers)
        .WithValueField(0, 4, out dataFrameSize, name: "DFS")
        .WithValueField(4, 2, name: "FRF")
        .WithTaggedFlag("SCPH", 6)
        .WithTaggedFlag("SCPOL", 7)
        .WithValueField(8, 2, out tmod, name: "TMOD")
        .WithTaggedFlag("SLV_OE", 10)
        .WithTaggedFlag("SRL", 11)
        .WithValueField(12, 4, out controlFrameSize, name: "CFS")
        .WithValueField(16, 5, out dataFrameSize32, name: "DFS_32")
        .WithValueField(21, 2, out frameFormat, name: "SPI_FRF")
        .WithReservedBits(23, 1)
        .WithTaggedFlag("SSTE", 24)
        .WithValueField(25, 7);

      Registers.CTRLR1.Define(registers)
        .WithValueField(0, 16, out numberOfDataFrames, name: "NDF")
        .WithReservedBits(16, 16);

      Registers.SSIENR.Define(registers)
        .WithFlag(0, writeCallback: (_, value) =>
        {
          bool startClock = value && clockDivider.Value != 0;
          lock (transferLock)
          {
            if (ssiEnabled == value)
            {
              return;
            }
            receiveBuffer.Clear();
            transmitBuffer.Clear();
            chipSelect.OnGPIO(0, value);
            if (startClock)
            {
              state = State.Instruction;
            }
            ssiEnabled = value;
          }

          if (startClock)
          {
            this.Log(LogLevel.Noisy, "Enabling clocking thread, transmission started");
            clockingThread.Start();
          }
          else
          {
            this.Log(LogLevel.Noisy, "Disabling clocking thread, transmission finished");
            clockingThread.Stop();
          }
          UpdateInterrupt();
        }, valueProviderCallback: _ => ssiEnabled, name: "ENABLED")
        .WithReservedBits(1, 31);

      Registers.MWCR.Define(registers)
        .WithTaggedFlag("MWMOD", 0)
        .WithTaggedFlag("MDD", 1)
        .WithTaggedFlag("MHS", 2)
        .WithReservedBits(3, 29);

      Registers.SER.Define(registers)
        .WithFlag(0, out slaveEnabled, writeCallback: (_, value) =>
        {
          lock (transferLock)
          {
            chipSelect.OnGPIO(0, value);
          }
        }, name: "CS")
        .WithReservedBits(1, 31);

      Registers.BAUDR.Define(registers)
        .WithValueField(0, 16, out clockDivider, writeCallback: (_, value) =>
        {
          RecalculateFrequencies();
        }, name: "SCKDV")
        .WithReservedBits(16, 16);

      Registers.TXFTLR.Define(registers)
        .WithValueField(0, 8, out transmitFifoThreshold, writeCallback: (_, __) => UpdateInterrupt(), name: "TFT")
        .WithReservedBits(8, 24);

      Registers.RXFTLR.Define(registers)
        .WithValueField(0, 8, out receiveFifoThreshold, writeCallback: (_, __) => UpdateInterrupt(), name: "RFT")
        .WithReservedBits(8, 24);

      Registers.TXFLR.Define(registers)
        .WithValueField(0, 8, valueProviderCallback: _ => (byte)CountOf(transmitBuffer), name: "TXFTL")
        .WithReservedBits(8, 24);

      Registers.RXFLR.Define(registers)
        .WithValueField(0, 8, valueProviderCallback: _ => (byte)CountOf(receiveBuffer), name: "RXFTL")
        .WithReservedBits(8, 24);

      Registers.SR.Define(registers)
        .WithFlag(0, out busy, name: "BUSY")
        .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => CountOf(transmitBuffer) < 16,
            name: "TFNF")
        .WithFlag(2, FieldMode.Read, valueProviderCallback: _ => CountOf(transmitBuffer) == 0,
            name: "TFE")
        .WithFlag(3, FieldMode.Read, valueProviderCallback: _ => CountOf(receiveBuffer) > 0,
            name: "RFNE")
        .WithFlag(4, FieldMode.Read, valueProviderCallback: _ => CountOf(receiveBuffer) == 16,
            name: "RFF")
        .WithTaggedFlag("TXE", 5)
        .WithTaggedFlag("DCOL", 6)
        .WithReservedBits(7, 25);

      Registers.IMR.Define(registers)
        .WithValueField(0, 6, out interruptMask, writeCallback: (_, __) => UpdateInterrupt(), name: "IMR")
        .WithReservedBits(6, 26);

      Registers.ISR.Define(registers)
        .WithValueField(0, 6, FieldMode.Read, valueProviderCallback: _ => RawInterrupts & interruptMask.Value, name: "ISR")
        .WithReservedBits(6, 26);

      Registers.RISR.Define(registers)
        .WithValueField(0, 6, FieldMode.Read, valueProviderCallback: _ => RawInterrupts, name: "RISR")
        .WithReservedBits(6, 26);

      DefineInterruptClear(Registers.TXOICR, TransmitOverflow);
      DefineInterruptClear(Registers.RXOICR, ReceiveOverflow);
      DefineInterruptClear(Registers.RXUICR, ReceiveUnderflow);
      DefineInterruptClear(Registers.MSTICR, MultiMasterContention);
      DefineInterruptClear(Registers.ICR, TransmitOverflow | ReceiveOverflow | ReceiveUnderflow | MultiMasterContention);

      Registers.DMACR.Define(registers)
        .WithFlag(0, valueProviderCallback: _ => rxDmaEnabled,
          writeCallback: (_, value) =>
          {
            rxDmaEnabled = value;
          }, name: "RDMAE")
        .WithFlag(1, valueProviderCallback: _ => txDmaEnabled,
          writeCallback: (_, value) =>
          {
            if (value && !txDmaEnabled)
            {
              txDmaEnabled = true;
              if (clockDivider.Value != 0)
              {
                dreqThread.Start();
              }
            }
            if (!value && txDmaEnabled)
            {
              txDmaEnabled = false;
              dreqThread.Stop();
            }
          }, name: "TDMAE")
        .WithReservedBits(2, 30);

      Registers.DMATDLR.Define(registers)
        .WithValueField(0, 8, name: "DMATDLR")
        .WithReservedBits(8, 24);

      Registers.DMARDLR.Define(registers)
        .WithValueField(0, 8, name: "DMARDL")
        .WithReservedBits(8, 24);

      Registers.IDR.Define(registers)
        .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => idcode, name: "IDCODE");

      Registers.SSI_VERSION_ID.Define(registers)
        .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => ssi_comp_version, name: "SSI_COMP_VERSION");

      Registers.DR0.Define(registers)
        .WithValueField(0, 32, valueProviderCallback: _ => PeripheralDataRead(),
            writeCallback: (_, value) => PeripheralDataWrite(value),
            name: "DR0"
        );

      int dr = 1;
      foreach (Registers r in Enum.GetValues(typeof(Registers)))
      {
        if (r >= Registers.DR1 && r <= Registers.DR35)
        {
          int i = dr;
          r.Define(registers)
            .WithValueField(0, 32, name: "DR" + i);
          ++dr;
        }
      }

      Registers.RX_SAMPLE_DLY.Define(registers)
        .WithValueField(0, 8, name: "RSD")
        .WithReservedBits(8, 24);

      Registers.SPI_CTRLR0.Define(registers)
        .WithValueField(0, 2, out transferType, name: "TRANS_TYPE")
        .WithValueField(2, 4, out addressLength, name: "ADDR_L")
        .WithReservedBits(6, 2)
        .WithValueField(8, 2, out instructionLength, name: "INST_L")
        .WithReservedBits(10, 1)
        .WithValueField(11, 5, out waitCycles, name: "WAIT_CYCLES")
        .WithTaggedFlag("SPI_DDR_EN", 16)
        .WithTaggedFlag("INST_DDR_EN", 17)
        .WithTaggedFlag("SPI_RXDS_EN", 18)
        .WithReservedBits(19, 5)
        .WithValueField(24, 8, out xipCmd, name: "XIP_CMD");
    }
    private DoubleWordRegisterCollection registers;

    private uint idcode = 0x51535049;
    private uint ssi_comp_version = 0x3430412a;

    private CircularBuffer<UInt32> receiveBuffer;
    private CircularBuffer<UInt32> transmitBuffer;

    // TransferClock runs on the thread of any core, while another core accesses the registers.
    // It is called with the lock of the clock source taken and DMA accesses the registers with its own lock taken,
    // so clocking threads must not be changed and DREQs must not be signalled with this lock taken.
    private readonly object transferLock = new object();
    private int receivedFrames;
    private ulong latchedInterrupts;
    private bool interruptChanging;
    private IValueRegisterField interruptMask;

    // Bits of IMR, ISR and RISR
    private const ulong TransmitEmpty = 1 << 0;
    private const ulong TransmitOverflow = 1 << 1;
    private const ulong ReceiveUnderflow = 1 << 2;
    private const ulong ReceiveOverflow = 1 << 3;
    private const ulong ReceiveFull = 1 << 4;
    private const ulong MultiMasterContention = 1 << 5;

    private bool ssiEnabled;
    private IFlagRegisterField slaveEnabled;

    // I don't really have SSI simulation, so I can stub it with just timer right now
    private IManagedThread dreqThread;
    private IManagedThread clockingThread;
    private bool rxDmaEnabled;
    private bool txDmaEnabled;
    public GPIO IRQ { get; }
    public GPIO DmaTransmitDreq { get; }
    public GPIO DmaStreamDreq { get; }
    public IReadOnlyDictionary<int, IGPIO> Connections { get; }

    private ulong totalReceived;
    private ulong totalTransmitted;
    private const int TransmitRequestLine = 0;
    private const int ReceiveRequestLine = 1;

    private IValueRegisterField numberOfDataFrames;
    private IValueRegisterField dataFrameSize;
    private IValueRegisterField dataFrameSize32;
    private IValueRegisterField controlFrameSize;
    private IValueRegisterField xipCmd;
    private IValueRegisterField instructionLength;
    private IValueRegisterField addressLength;
    private IValueRegisterField tmod;
    private IValueRegisterField waitCycles;
    private IValueRegisterField transmitFifoThreshold;
    private IValueRegisterField receiveFifoThreshold;
    private IValueRegisterField frameFormat;
    private IValueRegisterField transferType;
    private IValueRegisterField clockDivider;
    private IGPIOReceiver chipSelect;
    private IFlagRegisterField busy;
    private int addressBytes;
    private int cyclesToWait;
    private int framesToTransfer;

    private IRPClocks clocks;
    private enum Registers
    {
      CTRLR0 = 0x0,
      CTRLR1 = 0x4,
      SSIENR = 0x8,
      MWCR = 0xC,
      SER = 0x10,
      BAUDR = 0x14,
      TXFTLR = 0x18,
      RXFTLR = 0x1C,
      TXFLR = 0x20,
      RXFLR = 0x24,
      SR = 0x28,
      IMR = 0x2c,
      ISR = 0x30,
      RISR = 0x34,
      TXOICR = 0x38,
      RXOICR = 0x3c,
      RXUICR = 0x40,
      MSTICR = 0x44,
      ICR = 0x48,
      DMACR = 0x4c,
      DMATDLR = 0x50,
      DMARDLR = 0x54,
      IDR = 0x58,
      SSI_VERSION_ID = 0x5c,
      DR0 = 0x60,
      DR1 = 0x64,
      DR35 = 0xec,
      RX_SAMPLE_DLY = 0xf0,
      SPI_CTRLR0 = 0xf4,
      TXD_DRIVE_EDGE = 0xf8
    }
  }
}
