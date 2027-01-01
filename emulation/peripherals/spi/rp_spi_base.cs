/**
 * rp_spi_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using System;
using System.Collections.Generic;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Utilities.Collections;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.SPI
{
  // SPI master and slave for both chips. The concrete classes only choose whether
  // TX always drives: on RP2350 it follows nSSPOE, so an idle master and a deselected
  // slave release the pin. On RP2040 TX always drives.
  // Times, idle levels and the rules of the slave are measured on RP2350 (tests/hardware/spi_questions),
  // RP2040 is assumed to be the same.
  // The master runs at 2 * bit rate, one step per half period of SCK, whether or not
  // a pin is selected, so the time of a transfer does not depend on the pins.
  public abstract class RpSpiBase : NullRegistrationPointPeripheralContainer<ISPIPeripheral>, IDoubleWordPeripheral, IBytePeripheral, IWordPeripheral, IKnownSize, IGPIOReceiver, IDataRequestSource
  {
    public long Size { get { return 0x1000; } }

    public const ulong aliasSize = 0x1000;
    public const ulong xorAliasOffset = 0x1000;
    public const ulong setAliasOffset = 0x2000;
    public const ulong clearAliasOffset = 0x3000;

    protected RpSpiBase(IMachine machine, RpGpioBase gpio, int id, IRPClocks clocks, ulong address, bool txAlwaysEnabled, int chipSelectPin = -1) : base(machine)
    {
      this.machine = machine;
      this.id = id;
      this.gpio = gpio;
      this.clocks = clocks;
      this.txAlwaysEnabled = txAlwaysEnabled;
      this.chipSelectPin = chipSelectPin;

      rxBuffer = new CircularBuffer<ushort>(FifoDepth);
      txBuffer = new CircularBuffer<ushort>(FifoDepth);
      IRQ = new GPIO();
      DMATransmitRequest = new GPIO();
      DMAReceiveRequest = new GPIO();
      Connections = new Dictionary<int, IGPIO> { { TransmitRequestLine, DMATransmitRequest }, { ReceiveRequestLine, DMAReceiveRequest } };

      registers = new DoubleWordRegisterCollection(this);
      DefineRegisters();

      periFrequency = clocks.PeripheralClockFrequency;
      _executionThread = machine.ObtainManagedThread(Step, 1);
      this.gpio.SubscribeOnFunctionChange(OnGpioFunctionSelect);
      this.gpio.LevelChanged += OnLevelChanged;
      clocks.OnPeripheralChange(UpdateFrequency);
      machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
      machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
      machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
      Reset();
    }

    [ConnectionRegion("XOR")]
    public virtual void WriteDoubleWordXor(long offset, uint value)
    {
      lock (transferLock)
      {
        registers.Write(offset, registers.Read(offset) ^ value);
      }
      NotifyAfterLock();
    }

    [ConnectionRegion("SET")]
    public virtual void WriteDoubleWordSet(long offset, uint value)
    {
      lock (transferLock)
      {
        registers.Write(offset, registers.Read(offset) | value);
      }
      NotifyAfterLock();
    }

    [ConnectionRegion("CLEAR")]
    public virtual void WriteDoubleWordClear(long offset, uint value)
    {
      lock (transferLock)
      {
        registers.Write(offset, registers.Read(offset) & (~value));
      }
      NotifyAfterLock();
    }

    [ConnectionRegion("XOR")]
    public virtual uint ReadDoubleWordXor(long offset)
    {
      uint result;
      lock (transferLock)
      {
        result = registers.Read(offset);
      }
      NotifyAfterLock();
      return result;
    }

    [ConnectionRegion("SET")]
    public virtual uint ReadDoubleWordSet(long offset)
    {
      uint result;
      lock (transferLock)
      {
        result = registers.Read(offset);
      }
      NotifyAfterLock();
      return result;
    }

    [ConnectionRegion("CLEAR")]
    public virtual uint ReadDoubleWordClear(long offset)
    {
      uint result;
      lock (transferLock)
      {
        result = registers.Read(offset);
      }
      NotifyAfterLock();
      return result;
    }

    public byte ReadByte(long offset)
    {
      return (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
    }

    public ushort ReadWord(long offset)
    {
      return (ushort)(ReadDoubleWord(offset & ~2L) >> (int)(offset & 2) * 8);
    }

    // Narrow writes are copied to all byte lanes and write the whole register. There is no
    // read before the write, it would take a word from the RX FIFO.
    public void WriteByte(long offset, byte value)
    {
      WriteDoubleWord(offset & ~3L, value * 0x01010101u);
    }

    public void WriteWord(long offset, ushort value)
    {
      WriteDoubleWord(offset & ~2L, value * 0x00010001u);
    }

    public uint ReadDoubleWord(long offset)
    {
      uint result;
      lock (transferLock)
      {
        result = registers.Read(offset);
      }
      NotifyAfterLock();
      return result;
    }

    public void WriteDoubleWord(long offset, uint value)
    {
      lock (transferLock)
      {
        registers.Write(offset, value);
      }
      NotifyAfterLock();
    }

    // IRQ and DREQ are raised after transferLock is released: the DMA calls back into DR.
    private void NotifyAfterLock()
    {
      if (interruptDirty)
      {
        interruptDirty = false;
        UpdateInterrupts();
      }
      if (dreqDirty)
      {
        dreqDirty = false;
        NotifyDreq();
      }
    }

    private void NotifyDreq()
    {
      if (dmaTxEnable && synchronousSerialPort && txCountVolatile < FifoDepth)
      {
        DMATransmitRequest.Blink();
      }
      if (dmaRxEnable && synchronousSerialPort && rxCountVolatile > 0)
      {
        DMAReceiveRequest.Blink();
      }
    }

    public int GetRequestLevel(int line)
    {
      if (line == TransmitRequestLine)
      {
        return dmaTxEnable && synchronousSerialPort ? FifoDepth - txCountVolatile : 0;
      }
      return dmaRxEnable && synchronousSerialPort ? rxCountVolatile : 0;
    }

    public ulong GetRequestTotal(int line)
    {
      return line == TransmitRequestLine ? totalTransmitted : totalReceived;
    }

    private void UpdateFrequency(long baseFrequency)
    {
      periFrequency = (ulong)baseFrequency;
      RecalculateClockRate();
    }

    private ulong EffectiveDivisor()
    {
      return clockPrescaleDivisor == 0 ? 256UL : (ulong)clockPrescaleDivisor;
    }

    private uint BitRate()
    {
      if (periFrequency == 0)
      {
        return 0;
      }
      return (uint)(periFrequency / (EffectiveDivisor() * (1UL + clockRate)));
    }

    private void RecalculateClockRate()
    {
      lock (transferLock)
      {
        uint rate = BitRate();
        if (rate != 0 && _executionThread.Frequency != (uint)(2UL * rate))
        {
          _executionThread.Frequency = (uint)(2UL * rate);
          this.Log(LogLevel.Debug, "SPI{0}: Changed frequency to: {1}", id, rate);
        }
        if (rate != 0)
        {
          cyclesPerStep = (uint)Math.Max(1UL, clocks.SystemClockFrequency / (2UL * rate));
        }
        else if (_executionThread.Frequency != 1)
        {
          _executionThread.Frequency = 1;
        }
        EnsureThreadLocked();
      }
    }

    private bool MasterCanStart()
    {
      return synchronousSerialPort && !masterSlaveSelect && txCountVolatile != 0 && BitRate() != 0;
    }

    private void EnsureThreadLocked()
    {
      if ((state == FrameState.Idle || state == FrameState.Timeout) && MasterCanStart())
      {
        // A word written while the receive timeout counts cancels it
        state = FrameState.Idle;
        StartFrameLocked();
        return;
      }
      if (state == FrameState.Idle)
      {
        if (threadRunning)
        {
          StopThreadLocked();
        }
      }
      else if (state == FrameState.Timeout)
      {
        if (BitRate() == 0)
        {
          StopThreadLocked();
        }
        else if (!threadRunning)
        {
          _executionThread.Start();
          threadRunning = true;
        }
      }
      else if (!threadRunning && BitRate() != 0)
      {
        _executionThread.Start();
        threadRunning = true;
      }
      else if (threadRunning && BitRate() == 0)
      {
        StopThreadLocked();
      }
    }

    private void StopThreadLocked()
    {
      if (threadRunning)
      {
        _executionThread.Stop();
        threadRunning = false;
      }
    }

    private RpGpioFunction Func(RpGpioFunction baseFunction)
    {
      return (RpGpioFunction)((int)baseFunction + 4 * id);
    }

    private ulong Mask(RpGpioFunction function)
    {
      return gpio.GetFunctionBitmask(function);
    }

    private void DriveMask(ulong mask, RpGpioFunction function, bool level, bool enable)
    {
      for (; mask != 0; mask &= mask - 1)
      {
        int pin = System.Numerics.BitOperations.TrailingZeroCount(mask);
        if (pin < gpio.NumberOfPins)
        {
          gpio.DrivePin(pin, level, enable, function);
        }
      }
    }

    private void DriveSck(bool level)
    {
      sckLevel = level;
      DriveMask(Mask(Func(RpGpioFunction.SPI0_SCK)), Func(RpGpioFunction.SPI0_SCK), level, !masterSlaveSelect);
    }

    private void DriveCs(bool level)
    {
      csLevel = level;
      DriveMask(Mask(Func(RpGpioFunction.SPI0_CSN)), Func(RpGpioFunction.SPI0_CSN), level, !masterSlaveSelect);
    }

    // On RP2040 the output of TX is always on
    private void DriveTx(bool level, bool enable)
    {
      txLevel = level;
      txEnable = enable || txAlwaysEnabled;
      DriveMask(Mask(Func(RpGpioFunction.SPI0_TX)), Func(RpGpioFunction.SPI0_TX), level, txEnable);
    }

    private bool ReadRx()
    {
      return ((ulong)gpio.GetGpioStateBitmap() & Mask(Func(RpGpioFunction.SPI0_RX))) != 0;
    }

    private bool CsPinsSelected()
    {
      return Mask(Func(RpGpioFunction.SPI0_CSN)) != 0;
    }

    // FRF = 3 is reserved, it works as Motorola
    private bool IsMotorola => frameFormat != 1 && frameFormat != 2;

    // SCK and CSn are inputs of a slave. SPO is only used by Motorola frames
    private void DriveIdle()
    {
      if (frameFormat == 1)
      {
        DriveSck(false);
        DriveCs(false);
      }
      else
      {
        DriveSck(IsMotorola && clockPolarity);
        DriveCs(true);
      }
      DriveTx(false, false);
    }

    // Pins are taken from the GPIO bitmask at every step, so a pin that moves away from SPI is not driven any more.
    // Here a new pin gets the present level.
    private void OnGpioFunctionSelect(int pin, RpGpioFunction function)
    {
      if (function == Func(RpGpioFunction.SPI0_SCK))
      {
        gpio.DrivePin(pin, sckLevel, !masterSlaveSelect, function);
      }
      else if (function == Func(RpGpioFunction.SPI0_CSN))
      {
        gpio.DrivePin(pin, csLevel, !masterSlaveSelect, function);
        UpdateSlaveSelect();
      }
      else if (function == Func(RpGpioFunction.SPI0_TX))
      {
        gpio.DrivePin(pin, txLevel, txEnable, function);
      }
      else if (function == Func(RpGpioFunction.SPI0_RX))
      {
        gpio.DrivePin(pin, false, false, function);
      }
    }

    public void OnGPIO(int number, bool value)
    {
    }

    private enum FrameState
    {
      Idle,
      Bits,
      Tail,
      Gap,
      Timeout
    }

    private void Step()
    {
      bool inFrame;
      lock (transferLock)
      {
        StepLocked();
        inFrame = state != FrameState.Idle && state != FrameState.Timeout;
      }
      NotifyAfterLock();
      if (inFrame)
      {
        // The virtual time does not move between the steps of one quantum. A PIO that reads the pins has to be told
        // how long this level lasts, otherwise it sees only the last one
        gpio.ReevaluatePio(cyclesPerStep);
      }
    }

    private void StepLocked()
    {
      switch (state)
      {
        case FrameState.Bits:
          if (frameFormat == 1)
          {
            StepTiBitsLocked();
          }
          else if (frameFormat == 2)
          {
            StepMicrowireBitsLocked();
          }
          else
          {
            StepBitsLocked();
          }
          break;
        case FrameState.Tail:
          if (frameFormat == 1)
          {
            StepTiTailLocked();
          }
          else if (frameFormat == 2)
          {
            StepMicrowireTailLocked();
          }
          else
          {
            StepTailLocked();
          }
          break;
        case FrameState.Gap:
          // One half period with CSn high between frames, SPH = 0. The new frame
          // starts at the end of this step.
          StartFrameLocked();
          break;
        case FrameState.Timeout:
          if (MasterCanStart())
          {
            state = FrameState.Idle;
            StartFrameLocked();
            break;
          }
          if (--timeoutCount <= 0)
          {
            receiveTimeout = true;
            state = FrameState.Idle;
            interruptDirty = true;
            StopThreadLocked();
          }
          break;
        default:
          if (MasterCanStart())
          {
            StartFrameLocked();
          }
          else
          {
            StopThreadLocked();
          }
          break;
      }
    }

    private void StartFrameLocked(bool fromFrame = false)
    {
      if (frameFormat == 1)
      {
        StartTiFrameLocked();
        return;
      }
      if (frameFormat == 2)
      {
        StartMicrowireFrameLocked(fromFrame, false);
        return;
      }
      if (!TakeTx(out shiftTx))
      {
        state = FrameState.Idle;
        return;
      }
      // CR0 written in a frame works from the next one
      frameBits = dataSize;
      framePhase = clockPhase;
      shiftTx &= FrameMask(frameBits);
      half = 0;
      shiftRx = 0;
      // The loopback is inside of the controller
      deviceActive = !loopbackMode && RegisteredPeripheral != null && (chipSelectPin < 0 || chipSelectLow);
      deviceResponse = deviceActive ? DeviceTransmitFrame(shiftTx) : (ushort)0;
      if (frameFormat == 3)
      {
        this.Log(LogLevel.Warning, "SPI{0}: Frame format {1} is not implemented, transferring as Motorola", id, frameFormat);
      }
      state = FrameState.Bits;
      DriveCs(false);
      if (!fromFrame)
      {
        DriveTx(false, true);
      }
      if (!threadRunning)
      {
        _executionThread.Start();
        threadRunning = true;
      }
    }

    private void StartTiFrameLocked()
    {
      if (!TakeTx(out shiftTx))
      {
        state = FrameState.Idle;
        return;
      }
      frameBits = dataSize;
      framePhase = false; // SPO and SPH do not affect TI
      shiftTx &= FrameMask(frameBits);
      half = 0;
      shiftRx = 0;
      nextFrameValid = false;
      deviceActive = !loopbackMode && RegisteredPeripheral != null && (chipSelectPin < 0 || chipSelectLow);
      deviceResponse = deviceActive ? DeviceTransmitFrame(shiftTx) : (ushort)0;
      state = FrameState.Bits;
      DriveCs(true);
      DriveSck(true);
      DriveTx(false, false);
      if (!threadRunning)
      {
        _executionThread.Start();
        threadRunning = true;
      }
    }

    private void StartMicrowireFrameLocked(bool fromFrame, bool continuation)
    {
      if (!TakeTx(out shiftTx))
      {
        state = FrameState.Idle;
        return;
      }
      frameBits = dataSize;
      framePhase = false; // SPO and SPH do not affect Microwire
      shiftTx &= 0xff; // The control packet is always 8 bits
      half = 0;
      shiftRx = 0;
      microwireContinuation = continuation;
      deviceActive = !loopbackMode && RegisteredPeripheral != null && (chipSelectPin < 0 || chipSelectLow);
      deviceResponse = deviceActive ? DeviceTransmitMicrowireFrame(shiftTx) : (ushort)0;
      state = FrameState.Bits;
      if (!continuation)
      {
        DriveCs(false);
        DriveSck(false);
        DriveTx(false, !fromFrame);
      }
      if (!threadRunning)
      {
        _executionThread.Start();
        threadRunning = true;
      }
    }

    // Feeds one frame to a registered device: 1 byte for 4-8 bits, 2 bytes high first
    // for 9-16 bits. The response is cut to the size of the frame.
    private ushort DeviceTransmitFrame(ushort value)
    {
      if (frameBits > 8)
      {
        byte high = RegisteredPeripheral.Transmit((byte)(value >> 8));
        byte low = RegisteredPeripheral.Transmit((byte)value);
        ushort response = (ushort)((high << 8) | low);
        if (frameBits != 16 && deviceFrameBitsWarned != frameBits)
        {
          this.Log(LogLevel.Warning, "SPI{0}: {1}-bit frames need a device model for their exact width", id, frameBits);
          deviceFrameBitsWarned = frameBits;
        }
        return (ushort)(response & FrameMask(frameBits));
      }
      return (ushort)(RegisteredPeripheral.Transmit((byte)value) & FrameMask(frameBits));
    }

    // Microwire sends an 8-bit control packet, then zeros while the device answers.
    // The response of the control packet is not received by the master.
    private ushort DeviceTransmitMicrowireFrame(ushort value)
    {
      RegisteredPeripheral.Transmit((byte)value);
      if (frameBits > 8)
      {
        byte high = RegisteredPeripheral.Transmit(0);
        byte low = RegisteredPeripheral.Transmit(0);
        if (frameBits != 16 && deviceFrameBitsWarned != frameBits)
        {
          this.Log(LogLevel.Warning, "SPI{0}: {1}-bit frames need a device model for their exact width", id, frameBits);
          deviceFrameBitsWarned = frameBits;
        }
        return (ushort)(((high << 8) | low) & FrameMask(frameBits));
      }
      return (ushort)(RegisteredPeripheral.Transmit(0) & FrameMask(frameBits));
    }

    private static ushort FrameMask(int bits)
    {
      return (ushort)((1 << bits) - 1);
    }

    private void StepBitsLocked()
    {
      ++half;
      if (half == 1)
      {
        PresentBitLocked(0);
        if (framePhase)
        {
          DriveSck(!clockPolarity);
        }
        return;
      }
      if ((half & 1) == 1)
      {
        // Presentation edge
        PresentBitLocked(half / 2);
        DriveSck(!sckLevel);
        return;
      }
      // Capture edge: sample the RX bit before the SCK level changes
      bool bit = CaptureBitLocked(half / 2 - 1);
      DriveSck(!sckLevel);
      shiftRx = (ushort)((shiftRx << 1) | Convert.ToUInt16(bit));
      if (half / 2 == frameBits)
      {
        PushReceivedLocked(shiftRx);
        shiftRx = 0;
        if (MasterCanStart() && framePhase)
        {
          // Back to back, CSn stays low
          StartFrameLocked(true);
        }
        else
        {
          state = FrameState.Tail;
          tailStep = 0;
        }
      }
    }

    private void PresentBitLocked(int index)
    {
      DriveTx(((shiftTx >> (frameBits - 1 - index)) & 1) != 0, true);
    }

    private bool CaptureBitLocked(int index)
    {
      if (deviceActive)
      {
        return ((deviceResponse >> (frameBits - 1 - index)) & 1) != 0;
      }
      if (loopbackMode)
      {
        // Microwire is half duplex: TX is released during the data packet.
        return frameFormat == 2 ? false : ((shiftTx >> (frameBits - 1 - index)) & 1) != 0;
      }
      return ReadRx();
    }

    private void StepTiBitsLocked()
    {
      ++half;
      if (half == 1)
      {
        // The first half of the FSS pulse: SCK falls and TX becomes enabled.
        DriveSck(false);
        DriveTx(false, true);
        return;
      }
      if (half == 2)
      {
        // FSS goes low and the first data bit is presented on the rising edge.
        DriveCs(false);
        PresentBitLocked(0);
        DriveSck(true);
        return;
      }
      if ((half & 1) == 1)
      {
        // TI samples RX on the falling edge.
        int index = (half - 3) / 2;
        bool bit = CaptureBitLocked(index);
        DriveSck(false);
        shiftRx = (ushort)((shiftRx << 1) | Convert.ToUInt16(bit));
        if (index == frameBits - 1)
        {
          PushReceivedLocked(shiftRx);
          shiftRx = 0;
          if (nextFrameValid)
          {
            // The next FSS pulse started on the previous LSB rising edge. This
            // falling edge is its first half; the next rising edge starts data.
            frameBits = dataSize;
            framePhase = false;
            shiftTx = (ushort)(nextShiftTx & FrameMask(frameBits));
            half = 1;
            deviceActive = !loopbackMode && RegisteredPeripheral != null && (chipSelectPin < 0 || chipSelectLow);
            deviceResponse = deviceActive ? DeviceTransmitFrame(shiftTx) : (ushort)0;
            nextFrameValid = false;
            // TX keeps the last bit until the next rising edge, this one samples it
          }
          else
          {
            state = FrameState.Tail;
            tailStep = 0;
          }
        }
        return;
      }
      // Both devices present TX on the rising edge. On the last LSB rising
      // edge the next FSS pulse starts, before the LSB is captured.
      int nextIndex = half / 2 - 1;
      PresentBitLocked(nextIndex);
      DriveSck(true);
      if (half == 2 * frameBits && MasterCanStart() && TakeTx(out nextShiftTx))
      {
        nextFrameValid = true;
        DriveCs(true);
        FinishDeviceFrameLocked();
      }
    }

    private void StepTiTailLocked()
    {
      ++tailStep;
      if (tailStep == 1)
      {
        return;
      }
      // TX is released, its level stays at the last bit
      DriveCs(false);
      DriveTx(txLevel, false);
      FinishDeviceFrameLocked();
      if (MasterCanStart())
      {
        StartFrameLocked();
      }
      else
      {
        state = FrameState.Idle;
        EndBusyLocked();
      }
    }

    private bool MicrowireControlBitLocked(int index)
    {
      return ((shiftTx >> (7 - index)) & 1) != 0;
    }

    private void StepMicrowireBitsLocked()
    {
      ++half;
      if (half == 1)
      {
        DriveTx(MicrowireControlBitLocked(0), !microwireContinuation);
        DriveSck(false);
        return;
      }
      if (half == 2)
      {
        if (microwireContinuation)
        {
          DriveTx(MicrowireControlBitLocked(0), true);
        }
        DriveSck(true); // Control RX is sampled here, but is not stored yet.
        return;
      }
      if (half <= 16)
      {
        if ((half & 1) == 1)
        {
          DriveTx(MicrowireControlBitLocked(half / 2), true);
          DriveSck(false);
        }
        else
        {
          DriveSck(true);
        }
        return;
      }
      if (half == 17)
      {
        // The falling edge after the control packet
        DriveSck(false);
        DriveTx(false, true);
        return;
      }
      if (half == 18)
      {
        // One wait clock before the data packet, TX is released on its rising edge
        DriveSck(true);
        DriveTx(false, false);
        return;
      }
      if (half == 19)
      {
        DriveSck(false);
        return;
      }
      if ((half & 1) == 0)
      {
        // Data RX is sampled on the rising edge, DSS + 1 bits.
        int index = (half - 20) / 2;
        bool bit = CaptureBitLocked(index);
        DriveSck(true);
        shiftRx = (ushort)((shiftRx << 1) | Convert.ToUInt16(bit));
        if (index == frameBits - 1)
        {
          PushReceivedLocked(shiftRx);
          shiftRx = 0;
          if (MasterCanStart())
          {
            // The next control packet follows directly; no tail clock between frames.
            StartMicrowireFrameLocked(true, true);
          }
          else
          {
            state = FrameState.Tail;
            tailStep = 0;
          }
        }
      }
      else
      {
        DriveSck(false);
      }
    }

    private void StepMicrowireTailLocked()
    {
      ++tailStep;
      if (tailStep == 1)
      {
        DriveSck(false); // The falling edge after the last data bit.
        return;
      }
      DriveCs(true);
      DriveTx(false, false);
      FinishDeviceFrameLocked();
      if (MasterCanStart())
      {
        StartFrameLocked();
      }
      else
      {
        state = FrameState.Idle;
        EndBusyLocked();
      }
    }

    private void FinishDeviceFrameLocked()
    {
      if (chipSelectPin < 0 && RegisteredPeripheral != null && CsPinsSelected())
      {
        RegisteredPeripheral.FinishTransmission();
      }
    }

    private void StepTailLocked()
    {
      ++tailStep;
      if (tailStep == 1)
      {
        // Half a period after the last capture: SCK idle, TX low. The output of TX
        // stays on until BSY ends, so it is still enabled on RP2350 here.
        DriveSck(clockPolarity);
        DriveTx(false, true);
        return;
      }
      DriveCs(true);
      if (chipSelectPin < 0 && RegisteredPeripheral != null && CsPinsSelected())
      {
        RegisteredPeripheral.FinishTransmission();
      }
      DriveTx(false, false);
      if (MasterCanStart())
      {
        if (framePhase)
        {
          StartFrameLocked();
        }
        else
        {
          state = FrameState.Gap;
        }
        return;
      }
      state = FrameState.Idle;
      EndBusyLocked();
    }

    private void EndBusyLocked()
    {
      if (rxCountVolatile != 0)
      {
        // RTRIS comes 32 periods after the end of BSY, 64 half periods
        timeoutCount = 64;
        state = FrameState.Timeout;
        if (!threadRunning)
        {
          _executionThread.Start();
          threadRunning = true;
        }
      }
      else
      {
        StopThreadLocked();
      }
    }

    private void DropFrameLocked()
    {
      if (state != FrameState.Bits && state != FrameState.Tail && state != FrameState.Gap)
      {
        return;
      }
      state = FrameState.Idle;
      nextFrameValid = false;
      microwireContinuation = false;
      if (chipSelectPin < 0 && RegisteredPeripheral != null && CsPinsSelected())
      {
        RegisteredPeripheral.FinishTransmission();
      }
      DriveIdle();
      EndBusyLocked();
    }

    private void PushReceivedLocked(ushort value)
    {
      PushRx(value);
      dreqDirty = true;
      interruptDirty = true;
    }

    // The FIFOs are used by the registers, by the master and, under the lock of the pins, by the slave. fifoLock guards them and
    // the state of the slave. Nothing outside of this class may be called with it, so it can be taken with any other lock held
    private bool TakeTx(out ushort value)
    {
      lock (fifoLock)
      {
        if (!txBuffer.TryDequeue(out value))
        {
          return false;
        }
        ++totalTransmitted;
        SyncCounts();
      }
      dreqDirty = true;
      interruptDirty = true;
      return true;
    }

    private void PushRx(ushort value)
    {
      lock (fifoLock)
      {
        // A full RX FIFO keeps its contents, the new frame is lost
        if (rxBuffer.Count >= FifoDepth)
        {
          receiveOverrun = true;
          return;
        }
        rxBuffer.Enqueue(value);
        ++totalReceived;
        SyncCounts();
      }
    }

    private void SyncCounts()
    {
      rxCountVolatile = rxBuffer.Count;
      txCountVolatile = txBuffer.Count;
    }

    private uint RawInterruptStatus
    {
      get
      {
        uint status = 0;
        status |= receiveOverrun ? 1u << 0 : 0;
        status |= receiveTimeout ? 1u << 1 : 0;
        status |= rxCountVolatile >= FifoDepth / 2 ? 1u << 2 : 0;
        status |= txCountVolatile <= FifoDepth / 2 ? 1u << 3 : 0;
        return status;
      }
    }

    private void UpdateInterrupts()
    {
      IRQ.Set((RawInterruptStatus & interruptMask) != 0);
    }

    // ---- Slave mode ----

    // Called by the GPIO with the lock of the pins held, so transferLock can't be taken here
    private void OnLevelChanged(int pin, bool value)
    {
      if (pin == chipSelectPin)
      {
        chipSelectLow = !value;
        if (value && RegisteredPeripheral != null)
        {
          RegisteredPeripheral.FinishTransmission();
        }
      }
      if (!masterSlaveSelect || !synchronousSerialPort)
      {
        return;
      }
      if ((Mask(Func(RpGpioFunction.SPI0_SCK)) >> pin & 1UL) != 0)
      {
        if (frameFormat == 1)
        {
          SlaveTiClockEdge(value);
        }
        else if (frameFormat == 2)
        {
          SlaveMicrowireClockEdge(value);
        }
        else
        {
          SlaveClockEdge(value);
        }
      }
      else if ((Mask(Func(RpGpioFunction.SPI0_CSN)) >> pin & 1UL) != 0)
      {
        if (frameFormat == 1)
        {
          UpdateTiSlaveSelect(value);
        }
        else
        {
          UpdateSlaveSelect();
        }
      }
    }

    // CSn high drops a frame that is not complete. Without a pin CSn is 0, the slave is selected
    private void UpdateSlaveSelect()
    {
      if (frameFormat == 1)
      {
        return; // TI FSS is handled by UpdateTiSlaveSelect
      }
      bool level;
      lock (fifoLock)
      {
        var selected = masterSlaveSelect && synchronousSerialPort
          && ((ulong)gpio.GetGpioStateBitmap() & Mask(Func(RpGpioFunction.SPI0_CSN))) == 0;
        if (selected == slaveSelected)
        {
          return;
        }
        slaveSelected = selected;
        slaveInFrame = false;
        slaveFrameDone = false;
        slaveNextValid = false;
        slaveMicrowireWait = false;
        slaveMicrowireData = false;
        level = selected && BeginSlaveFrame();
        if (frameFormat == 2)
        {
          level = false;
        }
      }
      DriveSlaveTx(level);
      NotifySlave();
    }

    private bool SlaveBitLocked()
    {
      if (!slaveLoaded)
      {
        slaveLoaded = true;
        slaveShiftTx = 0;
      }
      return slaveBitsCaptured < frameBits && ((slaveShiftTx >> (frameBits - 1 - slaveBitsCaptured)) & 1) != 0;
    }

    private void UpdateTiSlaveSelect(bool value)
    {
      bool level = txLevel;
      lock (fifoLock)
      {
        if (!masterSlaveSelect || !synchronousSerialPort)
        {
          return;
        }
        if (value)
        {
          // FSS high starts a sync pulse. A pulse on the last LSB rising edge
          // also announces the next frame.
          if (!slaveInFrame || slaveFrameDone)
          {
            slaveSelected = true;
            level = BeginSlaveFrame();
            slaveTiSync = true;
          }
          else if (slaveBitsCaptured == frameBits - 1)
          {
            slaveNextValid = TakeTx(out slaveNextShiftTx);
            slaveTiSync = true;
          }
          else
          {
            // An unexpected early FSS pulse starts a new selection.
            slaveInFrame = false;
            slaveFrameDone = true;
            slaveSelected = true;
            level = BeginSlaveFrame();
            slaveTiSync = true;
          }
        }
        else if (slaveTiSync)
        {
          slaveTiSync = false;
          if (slaveInFrame)
          {
            level = SlaveBitLocked();
          }
        }
        else if (slaveFrameDone)
        {
          slaveSelected = false;
          slaveInFrame = false;
          level = false;
        }
      }
      DriveSlaveTx(level);
      NotifySlave();
    }

    private void SlaveTiClockEdge(bool sck)
    {
      bool level = txLevel;
      lock (fifoLock)
      {
        if (!slaveSelected)
        {
          return;
        }
        if (slaveTiSync)
        {
          bool lastBit = slaveInFrame && slaveBitsCaptured == frameBits - 1;
          if (sck && lastBit)
          {
            // FSS of the next frame rises together with SCK and can be seen first
            level = SlaveBitLocked();
          }
          else if (lastBit)
          {
            // This is both the previous LSB capture and the first half of the
            // next FSS pulse. Start the next frame without losing that bit.
            bool hasNext = slaveNextValid;
            ushort next = slaveNextShiftTx;
            CaptureSlaveBit();
            slaveNextValid = false;
            frameBits = dataSize;
            framePhase = false;
            slaveShiftTx = hasNext ? next : (ushort)0;
            slaveLoaded = hasNext;
            slaveShiftRx = 0;
            slaveBitsCaptured = 0;
            slaveInFrame = true;
            slaveFrameDone = false;
            slaveSelected = true;
            slaveTiSync = false;
            // TX keeps the last bit, the next rising edge presents the new frame
          }
        }
        else if (slaveInFrame)
        {
          if (sck)
          {
            level = SlaveBitLocked(); // TI presents TX on the rising edge
          }
          else
          {
            CaptureSlaveBit(); // and samples RX on the falling edge
            if (slaveFrameDone)
            {
              slaveSelected = false;
              level = false;
            }
          }
        }
      }
      DriveSlaveTx(level);
      NotifySlave();
    }

    private void SlaveMicrowireClockEdge(bool sck)
    {
      bool level = txLevel;
      lock (fifoLock)
      {
        if (!slaveSelected || !slaveInFrame)
        {
          return;
        }
        if (!slaveMicrowireData)
        {
          if (sck)
          {
            if (slaveMicrowireWait)
            {
              slaveMicrowireWait = false;
              slaveMicrowireData = true; // The following falling edge drives data bit 0
              slaveBitsCaptured = 0;
            }
            else
            {
              // Control RX is sampled on rising edges; no data is received yet.
              slaveShiftRx = (ushort)((slaveShiftRx << 1) | Convert.ToUInt16(ReadRx()));
              if (++slaveBitsCaptured == 8)
              {
                PushRx(slaveShiftRx);
                dreqDirty = true;
                interruptDirty = true;
                slaveShiftRx = 0;
                slaveBitsCaptured = 0;
                slaveMicrowireWait = true;
              }
            }
          }
        }
        else if (sck)
        {
          // The master samples data on rising edges. Count them to present the
          // following bit on the next falling edge.
          if (slaveBitsCaptured < frameBits)
          {
            ++slaveBitsCaptured;
          }
          if (slaveBitsCaptured == frameBits)
          {
            slaveNextValid = TakeTx(out slaveNextShiftTx);
          }
        }
        else if (slaveNextValid)
        {
          // The next control packet follows the last data bit without a tail clock.
          slaveShiftTx = slaveNextShiftTx;
          slaveLoaded = true;
          slaveNextValid = false;
          slaveMicrowireData = false;
          slaveMicrowireWait = false;
          slaveShiftRx = 0;
          slaveBitsCaptured = 0;
          level = false;
        }
        else if (slaveBitsCaptured < frameBits)
        {
          level = SlaveBitLocked();
        }
        else
        {
          level = false;
        }
      }
      DriveSlaveTx(level);
      NotifySlave();
    }

    private void SlaveClockEdge(bool sck)
    {
      bool level;
      lock (fifoLock)
      {
        if (!slaveSelected)
        {
          return;
        }
        level = txLevel;
        var firstEdge = sck != clockPolarity;
        if (!slaveInFrame)
        {
          if (firstEdge && framePhase && slaveFrameDone)
          {
            // SPH = 1: frames follow each other while CSn is low
            level = BeginSlaveFrame();
          }
          else if (!firstEdge && !framePhase)
          {
            // SPH = 0: the next frame needs CSn high first
            level = false;
          }
        }
        if (slaveInFrame)
        {
          if (firstEdge && !slaveLoaded)
          {
            // Nothing came to the TX FIFO in time, zeros are sent
            slaveLoaded = true;
            slaveShiftTx = 0;
          }
          if (firstEdge == framePhase)
          {
            level = slaveBitsCaptured < frameBits && ((slaveShiftTx >> (frameBits - 1 - slaveBitsCaptured)) & 1) != 0;
          }
          else
          {
            CaptureSlaveBit();
          }
        }
      }
      DriveSlaveTx(level);
      NotifySlave();
    }

    // With fifoLock. Returns the first bit
    private bool BeginSlaveFrame()
    {
      frameBits = dataSize;
      framePhase = IsMotorola && clockPhase;
      slaveShiftTx = 0;
      slaveShiftRx = 0;
      slaveNextShiftTx = 0;
      slaveNextValid = false;
      slaveTiSync = false;
      slaveMicrowireWait = false;
      slaveMicrowireData = false;
      slaveBitsCaptured = 0;
      slaveInFrame = true;
      slaveFrameDone = false;
      return LoadSlaveFrame();
    }

    // With fifoLock. A frame without a word waits for it until the first edge of SCK
    private bool LoadSlaveFrame()
    {
      slaveLoaded = TakeTx(out slaveShiftTx);
      return ((slaveShiftTx >> (frameBits - 1)) & 1) != 0;
    }

    private void CaptureSlaveBit()
    {
      slaveShiftRx = (ushort)((slaveShiftRx << 1) | Convert.ToUInt16(ReadRx()));
      if (++slaveBitsCaptured < frameBits)
      {
        return;
      }
      PushRx(slaveShiftRx);
      dreqDirty = true;
      interruptDirty = true;
      slaveInFrame = false;
      slaveFrameDone = true;
    }

    private void DriveSlaveTx(bool level)
    {
      bool formatEnabled = IsMotorola
        || (frameFormat == 1 && (!slaveTiSync || slaveBitsCaptured == frameBits - 1))
        || (frameFormat == 2 && slaveMicrowireData);
      var enable = slaveSelected && !slaveModeDisabled && formatEnabled;
      if (level != txLevel || (enable || txAlwaysEnabled) != txEnable)
      {
        DriveTx(level, enable);
      }
    }

    // The interrupt is raised at once, as the one of the GPIO. The DMA would write memory and pins with the lock of the pins held,
    // its request waits for the end of the quantum
    private void NotifySlave()
    {
      if (interruptDirty)
      {
        interruptDirty = false;
        UpdateInterrupts();
      }
      if (dreqDirty)
      {
        dreqDirty = false;
        if (dmaTxEnable || dmaRxEnable)
        {
          machine.LocalTimeSource.ExecuteInNearestSyncedState(_ => NotifyDreq());
        }
      }
    }

    public override void Reset()
    {
      lock (transferLock)
      {
        StopThreadLocked();
        state = FrameState.Idle;
        slaveInFrame = false;
        slaveFrameDone = false;
        slaveSelected = false;
        slaveLoaded = false;
        slaveNextShiftTx = 0;
        slaveNextValid = false;
        slaveTiSync = false;
        slaveMicrowireWait = false;
        slaveMicrowireData = false;
        lock (fifoLock)
        {
          rxBuffer.Clear();
          txBuffer.Clear();
          SyncCounts();
        }

        dataSize = 1;
        frameBits = 1;
        framePhase = false;
        frameFormat = 0;
        clockPolarity = false;
        clockPhase = false;
        clockRate = 0;
        loopbackMode = false;
        synchronousSerialPort = false;
        masterSlaveSelect = false;
        slaveModeDisabled = false;
        clockPrescaleDivisor = 0;
        half = 0;
        tailStep = 0;
        timeoutCount = 0;
        shiftTx = 0;
        shiftRx = 0;
        nextShiftTx = 0;
        nextFrameValid = false;
        microwireContinuation = false;
        deviceActive = false;
        deviceResponse = 0;
        deviceFrameBitsWarned = 0;
        interruptMask = 0;
        receiveOverrun = false;
        receiveTimeout = false;
        dmaRxEnable = false;
        dmaTxEnable = false;
        chipSelectLow = false;
        interruptDirty = false;
        dreqDirty = false;
        IRQ.Unset();
        DMATransmitRequest.Unset();
        DMAReceiveRequest.Unset();
        DriveIdle();
        UpdateFrequency((long)clocks.PeripheralClockFrequency);
      }
    }

    private void OnControlChanged()
    {
      if (!synchronousSerialPort || masterSlaveSelect)
      {
        DropFrameLocked();
      }
      if (state == FrameState.Idle || state == FrameState.Timeout)
      {
        // The outputs of SCK and CSn depend on the frame format
        DriveIdle();
      }
      UpdateSlaveSelect();
      if (masterSlaveSelect)
      {
        DriveSlaveTx(slaveSelected && txLevel);
      }
      dreqDirty = true;
      EnsureThreadLocked();
    }

    private void DefineRegisters()
    {
      Registers.SSPCR0.Define(registers)
        .WithValueField(0, 4, valueProviderCallback: _ => (ulong)(dataSize - 1),
          writeCallback: (_, value) => dataSize = (byte)(value + 1), name: "SSPCR0_DSS")
        .WithValueField(4, 2, valueProviderCallback: _ => (ulong)frameFormat,
          writeCallback: (_, value) =>
          {
            frameFormat = (byte)value;
            if (state == FrameState.Idle || state == FrameState.Timeout)
            {
              DriveIdle();
            }
          }, name: "SSPCR0_FRF")
        .WithFlag(6, valueProviderCallback: _ => clockPolarity,
          writeCallback: (_, value) =>
          {
            clockPolarity = (bool)value;
            if (state == FrameState.Idle || state == FrameState.Timeout)
            {
              DriveIdle();
            }
          }, name: "SSPCR0_SPO")
        .WithFlag(7, valueProviderCallback: _ => clockPhase,
          writeCallback: (_, value) => clockPhase = (bool)value, name: "SSPCR0_SPH")
        .WithValueField(8, 8, valueProviderCallback: _ => (ulong)clockRate,
          writeCallback: (_, value) =>
          {
            clockRate = (byte)value;
            RecalculateClockRate();
          }, name: "SSPCR0_SCR");

      Registers.SSPCR1.Define(registers)
        .WithFlag(0, valueProviderCallback: _ => loopbackMode,
          writeCallback: (_, value) => loopbackMode = value, name: "SSPCR1_LBM")
        .WithFlag(1, valueProviderCallback: _ => synchronousSerialPort,
          writeCallback: (_, value) => synchronousSerialPort = value, name: "SSPCR1_SSE")
        .WithFlag(2, valueProviderCallback: _ => masterSlaveSelect,
          writeCallback: (_, value) => masterSlaveSelect = value, name: "SSPCR1_MS")
        .WithFlag(3, valueProviderCallback: _ => slaveModeDisabled,
          writeCallback: (_, value) => slaveModeDisabled = value, name: "SSPCR1_SOD")
        .WithReservedBits(4, 28)
        // After all fields, a write may change the mode and SSE together
        .WithWriteCallback((_, __) => OnControlChanged());

      Registers.SSPDR.Define(registers)
        .WithValueField(0, 16, valueProviderCallback: _ =>
        {
          ushort ret;
          lock (fifoLock)
          {
            // Reading an empty RX FIFO returns 0 and has no side effects
            if (!rxBuffer.TryDequeue(out ret))
            {
              return 0;
            }
            SyncCounts();
          }
          if (rxCountVolatile == 0)
          {
            receiveTimeout = false;
            if (state == FrameState.Timeout)
            {
              state = FrameState.Idle;
              StopThreadLocked();
            }
          }
          dreqDirty = true;
          interruptDirty = true;
          return ret;
        }, writeCallback: (_, value) =>
        {
          Logger.Log(LogLevel.Noisy, "SPI{0}: Adding to queue: {1}", id, value);
          var first = false;
          var firstBit = false;
          lock (fifoLock)
          {
            // Writes to a full TX FIFO are ignored, as on the SPI controller
            if (txBuffer.Count >= FifoDepth)
            {
              return;
            }
            txBuffer.Enqueue((ushort)value);
            SyncCounts();
            if (slaveInFrame && !slaveLoaded)
            {
              first = true;
              firstBit = LoadSlaveFrame();
            }
          }
          if (first)
          {
            DriveSlaveTx(firstBit);
          }
          dreqDirty = true;
          interruptDirty = true;
          EnsureThreadLocked();
        }, name: "SSPDR_DATA");

      Registers.SSPSR.Define(registers)
        .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => txCountVolatile == 0, name: "SSPSR_TFE")
        .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => txCountVolatile < FifoDepth, name: "SSPSR_TNF")
        .WithFlag(2, FieldMode.Read, valueProviderCallback: _ => rxCountVolatile != 0, name: "SSPSR_RNE")
        .WithFlag(3, FieldMode.Read, valueProviderCallback: _ => rxCountVolatile >= FifoDepth, name: "SSPSR_RFF")
        .WithFlag(4, FieldMode.Read, valueProviderCallback: _ => state == FrameState.Bits || state == FrameState.Tail || state == FrameState.Gap || slaveInFrame || txCountVolatile != 0, name: "SSPSR_BSY")
        .WithReservedBits(5, 27);

      Registers.SSPIMSC.Define(registers)
        .WithValueField(0, 4, valueProviderCallback: _ => interruptMask,
          writeCallback: (_, value) =>
          {
            interruptMask = (uint)value;
            UpdateInterrupts();
          }, name: "SSPIMSC")
        .WithReservedBits(4, 28);

      Registers.SSPRIS.Define(registers)
        .WithValueField(0, 4, FieldMode.Read, valueProviderCallback: _ => RawInterruptStatus, name: "SSPRIS")
        .WithReservedBits(4, 28);

      Registers.SSPMIS.Define(registers)
        .WithValueField(0, 4, FieldMode.Read, valueProviderCallback: _ => RawInterruptStatus & interruptMask, name: "SSPMIS")
        .WithReservedBits(4, 28);

      Registers.SSPICR.Define(registers)
        .WithFlag(0, FieldMode.WriteOneToClear, writeCallback: (_, value) => { if (value) receiveOverrun = false; }, name: "SSPICR_RORIC")
        .WithFlag(1, FieldMode.WriteOneToClear, writeCallback: (_, value) =>
        {
          if (value)
          {
            receiveTimeout = false;
            if (rxCountVolatile != 0 && !masterSlaveSelect && (state == FrameState.Idle || state == FrameState.Timeout))
            {
              // The timeout starts again, 32 periods from now
              timeoutCount = 64;
              state = FrameState.Timeout;
              EnsureThreadLocked();
            }
          }
        }, name: "SSPICR_RTIC")
        .WithReservedBits(2, 30)
        .WithWriteCallback((_, __) => UpdateInterrupts());

      Registers.SSPCPSR.Define(registers)
        .WithValueField(0, 8, valueProviderCallback: _ => clockPrescaleDivisor,
          writeCallback: (_, value) =>
          {
            // Bit 0 reads 0, CPSR = 0 divides by 256
            clockPrescaleDivisor = (byte)(value & ~1u);
            RecalculateClockRate();
          }, name: "SSPCPSR_CPSDVSR");

      Registers.SSPDMACR.Define(registers)
        .WithFlag(0, valueProviderCallback: _ => dmaRxEnable,
          writeCallback: (_, value) =>
          {
            dmaRxEnable = value;
            dreqDirty = true;
          }, name: "SSPDMACR_RXDMAE")
        .WithFlag(1, valueProviderCallback: _ => dmaTxEnable,
          writeCallback: (_, value) =>
          {
            dmaTxEnable = value;
            dreqDirty = true;
          }, name: "SSPDMACR_TXDMAE")
        .WithReservedBits(2, 30);

      Registers.SSPPERIPHID0.Define(registers)
        .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0x22, name: "SSPPERIPHID0_PARTNUMBER0")
        .WithReservedBits(8, 24);
      Registers.SSPPERIPHID1.Define(registers)
            .WithValueField(0, 4, FieldMode.Read, valueProviderCallback: _ => 0x00, name: "SSPPERIPHID1_DESIGNER0")
            .WithValueField(4, 4, FieldMode.Read, valueProviderCallback: _ => 0x01, name: "SSPPERIPHID1_PARTNUMBER1}")
            .WithReservedBits(8, 24);
      Registers.SSPPERIPHID2.Define(registers)
            .WithValueField(0, 4, FieldMode.Read, valueProviderCallback: _ => 0x04, name: "SSPPERIPHID2_DESIGNER1")
            .WithValueField(4, 4, FieldMode.Read, valueProviderCallback: _ => 0x03, name: "SSPPERIPHID2_REVISION}")
            .WithReservedBits(8, 24);
      Registers.SSPPERIPHID3.Define(registers)
            .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0x00, name: "SSPPERIPHID3")
            .WithReservedBits(8, 24);

      Registers.SSPPCELLID0.Define(registers)
            .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0x0d, name: "SSPCELLID0")
            .WithReservedBits(8, 24);
      Registers.SSPPCELLID1.Define(registers)
            .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0xf0, name: "SSPCELLID1")
            .WithReservedBits(8, 24);
      Registers.SSPPCELLID2.Define(registers)
            .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0x05, name: "SSPCELLID2")
            .WithReservedBits(8, 24);
      Registers.SSPPCELLID3.Define(registers)
            .WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => 0xb1, name: "SSPCELLID3")
            .WithReservedBits(8, 24);
    }

    public GPIO IRQ { get; }
    public GPIO DMATransmitRequest { get; }
    public GPIO DMAReceiveRequest { get; }
    public IReadOnlyDictionary<int, IGPIO> Connections { get; }

    private const int FifoDepth = 8;
    private const int TransmitRequestLine = 0;
    private const int ReceiveRequestLine = 1;

    private readonly IMachine machine;
    private RpGpioBase gpio;
    private int id;
    private readonly bool txAlwaysEnabled;
    private readonly int chipSelectPin;

    private byte dataSize;
    private byte frameFormat;
    private bool clockPolarity;
    private bool clockPhase;
    private byte clockRate;
    private bool loopbackMode;
    private volatile bool synchronousSerialPort;
    private volatile bool masterSlaveSelect;
    private bool slaveModeDisabled;
    private byte clockPrescaleDivisor;
    private bool sckLevel;
    private bool csLevel;
    private bool txLevel;
    private bool txEnable;
    // DSS and SPH of the present frame
    private int frameBits;
    private bool framePhase;

    private DoubleWordRegisterCollection registers;

    private readonly CircularBuffer<ushort> rxBuffer;
    private readonly CircularBuffer<ushort> txBuffer;

    // SPI is executed on a thread since it must manage GPIO in realtime.
    // This is crucial for PIO <-> SPI interworking
    private IManagedThread _executionThread;
    private FrameState state = FrameState.Idle;
    private int half;
    private int tailStep;
    private int timeoutCount;
    private readonly object transferLock = new object();
    private uint interruptMask;
    private bool receiveOverrun;
    private bool receiveTimeout;
    private ushort shiftTx;
    private ushort shiftRx;
    private ushort nextShiftTx;
    private bool nextFrameValid;
    private bool microwireContinuation;
    private bool deviceActive;
    private ushort deviceResponse;
    private int deviceFrameBitsWarned;
    private bool threadRunning;
    private volatile bool interruptDirty;
    private volatile bool dreqDirty;

    // Read by the DMA without the lock of SPI
    private volatile int rxCountVolatile;
    private volatile int txCountVolatile;
    private volatile bool dmaRxEnable;
    private volatile bool dmaTxEnable;
    private volatile bool chipSelectLow;
    private ulong totalReceived;
    private ulong totalTransmitted;

    // Slave mode, guarded by fifoLock
    private readonly object fifoLock = new object();
    private bool slaveInFrame;
    private bool slaveFrameDone;
    private bool slaveSelected;
    private bool slaveLoaded;
    private ushort slaveShiftTx;
    private ushort slaveShiftRx;
    private ushort slaveNextShiftTx;
    private bool slaveNextValid;
    private bool slaveTiSync;
    private bool slaveMicrowireWait;
    private bool slaveMicrowireData;
    private int slaveBitsCaptured;

    private enum Registers
    {
      SSPCR0 = 0x0,
      SSPCR1 = 0x4,
      SSPDR = 0x8,
      SSPSR = 0xC,
      SSPCPSR = 0x10,
      SSPIMSC = 0x14,
      SSPRIS = 0x18,
      SSPMIS = 0x1C,
      SSPICR = 0x20,
      SSPDMACR = 0x24,
      SSPPERIPHID0 = 0xfe0,
      SSPPERIPHID1 = 0xfe4,
      SSPPERIPHID2 = 0xfe8,
      SSPPERIPHID3 = 0xfec,
      SSPPCELLID0 = 0xff0,
      SSPPCELLID1 = 0xff4,
      SSPPCELLID2 = 0xff8,
      SSPPCELLID3 = 0xffc
    }
    // Cycles of clk_sys in half a period of SCK
    private uint cyclesPerStep = 1;
    private ulong periFrequency;
    private IRPClocks clocks;
  }
}
