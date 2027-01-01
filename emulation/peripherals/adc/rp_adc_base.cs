/**
 * rp_adc_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Antmicro.Renode.Core;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Utilities;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals;
using Antmicro.Renode.Peripherals.Sensors;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Utilities.Collections;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Utilities.RESD;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Analog
{
  // Q1-Q10 were measured on RP2350B. RP2350A has five inputs (temperature on 4);
  // RP2040 is assumed to follow the same rules because the rig has no RP2040.
  public abstract class RpAdcBase : RP2040PeripheralBase, IDataRequestSource
  {
    protected RpAdcBase(IMachine machine, IRPClocks clocks, ulong address, byte selectedInputMask, ushort roundRobinMask) : base(machine, address)
    {
      this.selectedInputMask = selectedInputMask;
      this.roundRobinMask = roundRobinMask;
      this.fifo = new ushort[fifoSize];
      this.sampleProvider = new SensorSamplesFifo<ScalarSample>[channelsCount];
      this.resdStream = new RESDStream<VoltageSample>[channelsCount];
      this.defaultSample = new ScalarSample[channelsCount];
      for (int channel = 0; channel < channelsCount; ++channel)
      {
        sampleProvider[channel] = new SensorSamplesFifo<ScalarSample>();
        resdStream[channel] = null;
        defaultSample[channel] = new ScalarSample(0);
      }
      this.IRQ = new GPIO();
      this.DMARequest = new GPIO();
      this.Connections = new Dictionary<int, IGPIO> { { DmaRequestLine, DMARequest } };
      this.clockFrequency = clocks.AdcClockFrequency;
      this.lastSyncNs = machine.ClockSource.CurrentValue.TotalNanoseconds;
      this.eventTimer = new LimitTimer(machine.ClockSource, Math.Max(1UL, clockFrequency), this, "ADC",
        direction: Direction.Ascending, enabled: false, workMode: WorkMode.Periodic, eventEnabled: true);
      this.eventTimer.LimitReached += OnEventTimer;
      DefineRegisters();
      Reset();
      clocks.OnAdcChange(UpdateFrequency);
    }

    public void FeedVoltageSampleToChannel(int channel, string path)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        sampleProvider[channel].FeedSamplesFromFile(path);
      });
    }

    public void SetOnboardTemperature(double temperature)
    {
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        onboardTemperature = temperature;
      });
    }

    // ADC_AVDD is independent of IOVDD. It is an external input and survives a reset.
    private double referenceVoltage = 3.3;
    public double ReferenceVoltage
    {
      get => referenceVoltage;
      set
      {
        if (!(value > 0) || double.IsInfinity(value))
        {
          throw new RecoverableException("ReferenceVoltage has to be higher than 0 V");
        }
        ExecuteInLock(() =>
        {
          SynchronizeLocked();
          RescheduleLocked();
          referenceVoltage = value;
        });
        NotifyRequests();
      }
    }

    // The DMA asks for the level when a request comes and when a channel is started, so samples that
    // already wait in the FIFO are not lost. It calls both methods with its own lock, and OnEventTimer
    // calls the DMA with the lock of the clock source, so they must not take that lock.
    public int GetRequestLevel(int line)
    {
      if (line != DmaRequestLine)
      {
        return 0;
      }
      // THRESH does not delay DREQ (Q9). With THRESH = 0 an empty FIFO gives
      // no request either (decision D5), while stored samples are still moved.
      return Volatile.Read(ref dreqEnabled) ? Volatile.Read(ref fifoCount) : 0;
    }

    public ulong GetRequestTotal(int line)
    {
      if (line != DmaRequestLine)
      {
        return 0;
      }
      // This is a cumulative count of samples successfully added to the FIFO.
      // It deliberately survives Reset(), as required by IDataRequestSource.
      return Volatile.Read(ref totalSamples);
    }

    public void SetDefaultVoltageOnChannel(int channel, double voltage)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        defaultSample[channel] = new ScalarSample((decimal)voltage);
      });
    }

    public void FeedVoltageSampleToChannel(int channel, decimal valueInV, uint repeat)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        var sample = new ScalarSample(valueInV);
        for (int i = 0; i < repeat; ++i)
        {
          sampleProvider[channel].FeedSample(sample);
        }
      });
    }

    public void FeedVoltageSampleToChannel(int channel, decimal startValueInV, decimal stepDeltaInV, uint repeatSample, uint numberOfSamples)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        for (uint i = 0; i < numberOfSamples; ++i)
        {
          var sample = new ScalarSample(startValueInV + i * stepDeltaInV);
          for (uint j = 0; j < repeatSample; ++j)
          {
            sampleProvider[channel].FeedSample(sample);
          }
        }
      });
    }

    public void FeedSamplesFromRESD(ReadFilePath filePath, uint channel, uint resdChannel = 0,
        RESDStreamSampleOffset sampleOffsetType = RESDStreamSampleOffset.Specified, long sampleOffsetTime = 0)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        return;
      }
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        RescheduleLocked();
        try
        {
          resdStream[channel] = this.CreateRESDStream<VoltageSample>(filePath, resdChannel, sampleOffsetType, sampleOffsetTime);
        }
        catch (RESDException)
        {
          for (var channelId = 0; channelId < channelsCount; channelId++)
          {
            if (resdStream[channelId] != null)
            {
              resdStream[channelId].Dispose();
            }
          }
          throw new RecoverableException($"Could not load RESD channel {resdChannel} from {filePath}");
        }
      });
    }

    public override void Reset()
    {
      ExecuteInLock(() =>
      {
        base.Reset();
        dreqEnabled = false;
        enabled = false;
        ready = false;
        temperatureSensorEnabled = false;
        trigger = Trigger.Nothing;
        error = false;
        errorSticky = false;
        selectedInput = 0;
        roundRobinChannels = 0;
        conversionResult = 0;
        fifoEnabled = false;
        fifoShift = false;
        fifoError = false;
        fifoThreshold = 0;
        fifoUnderflowed = false;
        fifoOverflowed = false;
        Array.Clear(fifo, 0, fifo.Length);
        fifoRead = 0;
        fifoWrite = 0;
        fifoCount = 0;
        fifoIrqEnabled = false;
        fifoIrqForced = false;
        dividerIntegral = 0;
        dividerFrac = 0;

        converting = false;
        conversionInput = 0;
        conversionEndCycle = 0;
        lastConversionStartCycle = 0;
        haveLastConversionStart = false;
        dividerWriteCycle = 0;
        dividerTicks = 0;
        nextTickCycle = 1;
        currentCycle = 0;
        cycleRemainder = 0;
        lastSyncNs = machine.ClockSource.CurrentValue.TotalNanoseconds;
        eventTimer.Enabled = false;
        eventTimer.Limit = 0;
        eventTimer.Value = 0;
        timerScheduled = false;
        irqDirty = true;
        irqValue = false;
        dreqPulseCount = 0;
        dreqReset = true;
      });
      NotifyRequests();
    }

    private void OnEventTimer()
    {
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        // The time is rounded down to ns, so the event may still be a cycle ahead. Set the timer
        // again also then, the next period would be a whole conversion late.
        scheduledCycle = ulong.MaxValue;
        RescheduleLocked();
      });
      NotifyRequests();
    }

    private void UpdateFrequency(long frequency)
    {
      if (frequency < 0)
      {
        return;
      }
      ulong newFrequency = (ulong)frequency;
      ExecuteInLock(() =>
      {
        if (newFrequency == clockFrequency)
        {
          return;
        }
        ulong nowNs = machine.ClockSource.CurrentValue.TotalNanoseconds;
        if (clockFrequency == 0)
        {
          lastSyncNs = nowNs;
        }
        else
        {
          SynchronizeLocked();
        }
        clockFrequency = newFrequency;
        lastSyncNs = nowNs;
        if (newFrequency != 0)
        {
          eventTimer.Frequency = newFrequency;
        }
        RescheduleLocked();
      });
      NotifyRequests();
    }

    // Whole clk_adc cycles in the given time. The rest is kept for the next call, otherwise every
    // access to a register would lose a part of a cycle and polling would slow the conversions down.
    private ulong TakeCycles(ulong nanoseconds)
    {
      UInt128 scaled = (UInt128)nanoseconds * clockFrequency + cycleRemainder;
      cycleRemainder = (ulong)(scaled % 1000000000UL);
      return (ulong)(scaled / 1000000000UL);
    }

    // Bring the logical clk_adc cycle counter up to the machine time and process every event due before it.
    // The timer only supplies the next event; it does not run once per clk_adc cycle.
    private void SynchronizeLocked()
    {
      ulong nowNs = machine.ClockSource.CurrentValue.TotalNanoseconds;
      if (clockFrequency == 0)
      {
        lastSyncNs = nowNs;
        return;
      }
      if (nowNs <= lastSyncNs)
      {
        return;
      }
      currentCycle += TakeCycles(nowNs - lastSyncNs);
      lastSyncNs = nowNs;
      ProcessEventsLocked(currentCycle);
    }

    private void ProcessEventsLocked(ulong targetCycle)
    {
      while (true)
      {
        if (converting)
        {
          if (conversionEndCycle > targetCycle)
          {
            break;
          }
          FinishConversionLocked(conversionEndCycle);
          continue;
        }
        if (enabled && trigger == Trigger.StartMany && clockFrequency != 0 && nextTickCycle <= targetCycle)
        {
          OnTickLocked(nextTickCycle);
          continue;
        }
        break;
      }
    }

    private ulong? NextEventCycleLocked()
    {
      // Without IRQ or DMA there is no external observer between register accesses.
      // Synchronize on the next ADC access instead of running a timer per cycle.
      return RequestsActive ? NextConversionEventCycleLocked() : null;
    }

    private ulong? NextConversionEventCycleLocked()
    {
      if (clockFrequency == 0 || !enabled)
      {
        return null;
      }
      if (converting)
      {
        return conversionEndCycle;
      }
      if (trigger == Trigger.StartMany)
      {
        return nextTickCycle;
      }
      return null;
    }

    private bool RequestsActive => fifoIrqEnabled || fifoIrqForced || dreqEnabled;

    private void RescheduleLocked()
    {
      ulong? next = NextEventCycleLocked();
      if (!next.HasValue)
      {
        if (timerScheduled)
        {
          eventTimer.Enabled = false;
          timerScheduled = false;
        }
        return;
      }
      ulong remaining = next.Value > currentCycle ? next.Value - currentCycle : 1;
      if (!timerScheduled)
      {
        eventTimer.Limit = Math.Max(1UL, remaining);
        eventTimer.Value = 0;
        eventTimer.Enabled = true;
        scheduledCycle = next.Value;
        timerScheduled = true;
        return;
      }
      if (scheduledCycle != next.Value)
      {
        // Periodic mode stays enabled. Only the period and its starting value
        // need to change for the next event.
        eventTimer.Limit = Math.Max(1UL, remaining);
        eventTimer.Value = 0;
        scheduledCycle = next.Value;
      }
    }

    private void StartConversionLocked(ulong cycle)
    {
      converting = true;
      conversionInput = selectedInput;
      conversionEndCycle = cycle + sampleTime;
      lastConversionStartCycle = cycle;
      haveLastConversionStart = true;
      ready = false;
    }

    private void FinishConversionLocked(ulong cycle)
    {
      converting = false;
      conversionResult = GetSampleFromChannel(conversionInput);
      PushSampleLocked(conversionResult);
      IterateInputLocked();
      if (trigger == Trigger.StartOnce)
      {
        trigger = Trigger.Nothing;
      }
      if (enabled && trigger == Trigger.StartMany)
      {
        if (dividerIntegral == 0)
        {
          // DIV = 0 ignores FRAC and starts the next conversion at the end of this one.
          StartConversionLocked(cycle);
        }
        else
        {
          // Ticks during a conversion are lost. Skip them mathematically instead of
          // scheduling an event for every divider cycle.
          AdvanceDividerToLocked(cycle);
          ready = true;
        }
      }
      else
      {
        ready = enabled;
      }
    }

    private void OnTickLocked(ulong cycle)
    {
      dividerTicks++;
      nextTickCycle = DividerTickTime(dividerTicks + 1);
      if (!enabled || trigger != Trigger.StartMany || converting)
      {
        return;
      }
      if (haveLastConversionStart && cycle - lastConversionStartCycle < 97)
      {
        return;
      }
      StartConversionLocked(cycle);
    }

    private ulong DividerBase => dividerIntegral == 0 ? 1UL : (ulong)dividerIntegral + 1;
    private ulong DividerFraction => dividerIntegral == 0 ? 0UL : dividerFrac;

    private ulong DividerTickTime(ulong tick)
    {
      UInt128 cycles = (UInt128)tick * DividerBase + (UInt128)tick * DividerFraction / 256;
      return dividerWriteCycle + (ulong)cycles;
    }

    private ulong TicksSinceDividerWrite(ulong elapsed)
    {
      // tick(n) = write + n * base + floor(n * fraction / 256).
      // Solve tick(n) <= elapsed without iterating over all ticks.
      UInt128 numerator = ((UInt128)elapsed + 1) * 256 - 1;
      UInt128 denominator = (UInt128)DividerBase * 256 + DividerFraction;
      return (ulong)(numerator / denominator);
    }

    private void AdvanceDividerToLocked(ulong cycle)
    {
      if (cycle <= dividerWriteCycle)
      {
        return;
      }
      ulong ticks = TicksSinceDividerWrite(cycle - dividerWriteCycle);
      if (ticks <= dividerTicks)
      {
        return;
      }
      dividerTicks = ticks;
      nextTickCycle = DividerTickTime(dividerTicks + 1);
    }

    private void WriteDividerLocked(uint value)
    {
      dividerFrac = (byte)(value & 0xff);
      dividerIntegral = (ushort)((value >> 8) & 0xffff);
      dividerWriteCycle = currentCycle;
      dividerTicks = 0;
      nextTickCycle = DividerTickTime(1);
      // A DIV write is itself a tick. It starts immediately only when free-running
      // conversion is enabled and the previous start is old enough.
      if (enabled && trigger == Trigger.StartMany && !converting &&
          (!haveLastConversionStart || currentCycle - lastConversionStartCycle >= 97))
      {
        StartConversionLocked(currentCycle);
      }
    }

    private uint GetCsValue()
    {
      return (enabled ? 1u : 0u) |
        (temperatureSensorEnabled ? 2u : 0u) |
        (trigger == Trigger.StartMany ? 8u : 0u) |
        (ready ? 0x100u : 0u) |
        (error ? 0x200u : 0u) |
        (errorSticky ? 0x400u : 0u) |
        ((uint)selectedInput << 12) |
        ((uint)roundRobinChannels << 16);
    }

    private void WriteCsLocked(uint value)
    {
      bool oldEnabled = enabled;
      bool enableSet = !oldEnabled && (value & 1) != 0;
      Trigger oldTrigger = trigger;
      enabled = (value & 1) != 0;
      temperatureSensorEnabled = (value & 2) != 0;
      selectedInput = (byte)((value >> 12) & selectedInputMask);
      roundRobinChannels = (ushort)((value >> 16) & roundRobinMask);
      if ((value & 0x400) != 0)
      {
        errorSticky = false;
      }

      if ((value & 8) != 0)
      {
        trigger = Trigger.StartMany;
      }
      else if (oldTrigger != Trigger.StartOnce)
      {
        trigger = Trigger.Nothing;
      }

      if (!enabled)
      {
        converting = false;
        ready = false;
        if (oldTrigger == Trigger.StartOnce)
        {
          trigger = Trigger.Nothing;
        }
      }
      else if (!converting)
      {
        ready = true;
      }

      bool startOnce = (value & 4) != 0;
      if (startOnce && enabled && !enableSet && !converting && trigger != Trigger.StartMany)
      {
        trigger = Trigger.StartOnce;
        StartConversionLocked(currentCycle);
      }
      else if (enabled && trigger == Trigger.StartMany && !converting)
      {
        // Ticks while disabled are lost; START_MANY waits for the next one.
        AdvanceDividerToLocked(currentCycle);
        ready = true;
      }
      if (!enabled)
      {
        converting = false;
        ready = false;
      }
    }

    private void IterateInputLocked()
    {
      if (roundRobinChannels == 0)
      {
        return;
      }
      for (int channel = selectedInput + 1; channel < channelsCount; ++channel)
      {
        if ((roundRobinChannels & (1u << channel)) != 0)
        {
          selectedInput = (byte)channel;
          return;
        }
      }
      for (int channel = 0; channel < channelsCount; ++channel)
      {
        if ((roundRobinChannels & (1u << channel)) != 0)
        {
          selectedInput = (byte)channel;
          return;
        }
      }
    }

    private ushort GetSampleFromChannel(int channel)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        return 0;
      }
      if (channel == 4)
      {
        double voltage = -0.001721 * (onboardTemperature - 27) + 0.706;
        return !temperatureSensorEnabled ? (ushort)0 : VoltageToCode(voltage);
      }

      double sample = 0;
      if (resdStream[channel] == null)
      {
        if (sampleProvider[channel].TryDequeueNewSample())
        {
          sample = (double)sampleProvider[channel].Sample.Value;
        }
        else
        {
          sample = (double)defaultSample[channel].Value;
        }
      }
      else if (resdStream[channel].TryGetCurrentSample(this, (s) => s.Voltage, out var voltage, out _) == RESDStreamStatus.OK)
      {
        sample = (double)voltage / 1000000;
      }
      return VoltageToCode(sample);
    }

    private ushort VoltageToCode(double voltage)
    {
      if (double.IsNaN(voltage) || voltage <= 0)
      {
        return 0;
      }
      if (voltage >= referenceVoltage)
      {
        return (1 << 12) - 1;
      }
      double code = Math.Round(voltage / referenceVoltage * ((1 << 12) - 1));
      if (code <= 0)
      {
        return 0;
      }
      if (code >= (1 << 12) - 1)
      {
        return (1 << 12) - 1;
      }
      return (ushort)code;
    }

    private void PushSampleLocked(ushort sample)
    {
      if (!fifoEnabled)
      {
        return;
      }
      if (fifoCount == fifoSize)
      {
        fifoOverflowed = true;
      }
      else
      {
        fifo[fifoWrite] = fifoShift ? (ushort)(sample >> 4) : sample;
        fifoWrite = (fifoWrite + 1) % fifoSize;
        fifoCount++;
        totalSamples++;
        if (dreqEnabled)
        {
          dreqPulseCount++;
        }
      }
      UpdateRequestsLocked();
    }

    private ushort ReadFifoLocked(bool pop)
    {
      ushort result = fifo[fifoRead];
      if (fifoCount == 0)
      {
        fifoUnderflowed = true;
      }
      else if (pop)
      {
        fifoRead = (fifoRead + 1) % fifoSize;
        fifoCount--;
      }
      UpdateRequestsLocked();
      return result;
    }

    private void UpdateRequestsLocked()
    {
      bool newValue = (fifoCount >= fifoThreshold && fifoIrqEnabled) || fifoIrqForced;
      if (newValue || newValue != irqValue)
      {
        irqValue = newValue;
        irqDirty = true;
      }
      if (dreqEnabled && fifoThreshold == 0 && !dreqThresholdWarningLogged)
      {
        dreqThresholdWarningLogged = true;
        this.Log(LogLevel.Warning, "ADC DREQ with THRESH = 0 only requests samples stored in the FIFO");
      }
    }

    // The state is guarded by the lock of the clock source. OnEventTimer already runs with it, and the time
    // and the timer need it too, so a lock of the ADC would be taken in both orders and deadlock.
    private void ExecuteInLock(Action action)
    {
      machine.ClockSource.ExecuteInLock(action);
    }

    private void NotifyRequests()
    {
      if (!irqDirty && dreqPulseCount == 0 && !dreqReset)
      {
        return;
      }
      bool setIrq = false;
      bool irq = false;
      bool resetDreq = false;
      int pulses = 0;
      ExecuteInLock(() =>
      {
        setIrq = irqDirty;
        irq = irqValue;
        resetDreq = dreqReset;
        pulses = dreqPulseCount;
        irqDirty = false;
        dreqReset = false;
        dreqPulseCount = 0;
      });
      if (setIrq)
      {
        IRQ.Set(irq);
      }
      if (resetDreq)
      {
        DMARequest.Unset();
      }
      for (int i = 0; i < pulses; ++i)
      {
        DMARequest.Blink();
      }
    }

    private T ReadWithSync<T>(Func<T> read)
    {
      T result = default;
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        result = read();
        RescheduleLocked();
      });
      NotifyRequests();
      return result;
    }

    private void WriteWithSync(Action write)
    {
      ExecuteInLock(() =>
      {
        SynchronizeLocked();
        write();
        RescheduleLocked();
      });
      NotifyRequests();
    }

    private uint ReadAlias(long offset, Func<uint> read)
    {
      // An alias read returns the entry at the read pointer without popping it.
      return offset == (long)Registers.FIFO ? ReadFifoLocked(false) : read();
    }

    public override uint ReadDoubleWord(long offset)
    {
      return ReadWithSync(() => base.ReadDoubleWord(offset));
    }

    public override void WriteDoubleWord(long offset, uint value)
    {
      if (offset == (long)Registers.FIFO)
      {
        WriteWithSync(() => { });
        return;
      }
      WriteWithSync(() => base.WriteDoubleWord(offset, value));
    }

    public override byte ReadByte(long offset)
    {
      return ReadWithSync(() => base.ReadByte(offset));
    }

    public override ushort ReadWord(long offset)
    {
      return ReadWithSync(() => base.ReadWord(offset));
    }

    public override void WriteByte(long offset, byte value)
    {
      if ((offset & ~3L) == (long)Registers.FIFO)
      {
        WriteWithSync(() => { });
        return;
      }
      WriteWithSync(() => base.WriteByte(offset, value));
    }

    public override void WriteWord(long offset, ushort value)
    {
      if ((offset & ~3L) == (long)Registers.FIFO)
      {
        WriteWithSync(() => { });
        return;
      }
      WriteWithSync(() => base.WriteWord(offset, value));
    }

    // XOR and CLEAR clear a named flag; SET never does (measured on RP2350).
    protected override uint WriteOneToClearMask(long offset)
    {
      if (offset == (long)Registers.CS)
      {
        return 1u << 10;
      }
      if (offset == (long)Registers.FCS)
      {
        return (1u << 10) | (1u << 11);
      }
      return 0;
    }

    [ConnectionRegion("XOR")]
    public override void WriteDoubleWordXor(long offset, uint value)
    {
      WriteWithSync(() =>
      {
        if (offset != (long)Registers.FIFO)
        {
          base.WriteDoubleWordXor(offset, value);
        }
      });
    }

    [ConnectionRegion("SET")]
    public override void WriteDoubleWordSet(long offset, uint value)
    {
      WriteWithSync(() =>
      {
        if (offset != (long)Registers.FIFO)
        {
          base.WriteDoubleWordSet(offset, value);
        }
      });
    }

    [ConnectionRegion("CLEAR")]
    public override void WriteDoubleWordClear(long offset, uint value)
    {
      WriteWithSync(() =>
      {
        if (offset != (long)Registers.FIFO)
        {
          base.WriteDoubleWordClear(offset, value);
        }
      });
    }

    [ConnectionRegion("XOR")]
    public override uint ReadDoubleWordXor(long offset)
    {
      return ReadWithSync(() => ReadAlias(offset, () => base.ReadDoubleWordXor(offset)));
    }

    [ConnectionRegion("SET")]
    public override uint WriteDoubleWordSet(long offset)
    {
      return ReadWithSync(() => ReadAlias(offset, () => base.WriteDoubleWordSet(offset)));
    }

    [ConnectionRegion("CLEAR")]
    public override uint ReadDoubleWordClear(long offset)
    {
      return ReadWithSync(() => ReadAlias(offset, () => base.ReadDoubleWordClear(offset)));
    }

    private void DefineRegisters()
    {
      // CS is handled as one field so EN and START_ONCE in the same write can
      // be treated together, as on hardware.
      Registers.CS.Define(this)
        .WithValueField(0, 32, valueProviderCallback: _ => GetCsValue(),
          writeCallback: (_, value) => WriteCsLocked((uint)value), name: "CS");

      Registers.RESULT.Define(this)
        .WithValueField(0, 12, FieldMode.Read,
          valueProviderCallback: _ => conversionResult,
          name: "RESULT");

      Registers.FCS.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoEnabled,
          writeCallback: (_, value) =>
          {
            fifoEnabled = value;
            UpdateRequestsLocked();
          }, name: "EN")
        .WithFlag(1, valueProviderCallback: _ => fifoShift,
          writeCallback: (_, value) =>
          {
            fifoShift = value;
            UpdateRequestsLocked();
          }, name: "SHIFT")
        .WithFlag(2, valueProviderCallback: _ => fifoError,
          writeCallback: (_, value) =>
          {
            fifoError = value;
            UpdateRequestsLocked();
          }, name: "ERR")
        .WithFlag(3, valueProviderCallback: _ => dreqEnabled,
          writeCallback: (_, value) =>
          {
            dreqEnabled = value;
            if (value && fifoCount > 0)
            {
              // Enabling DREQ after samples arrived must wake a waiting DMA channel.
              dreqPulseCount++;
            }
            else if (!value)
            {
              dreqPulseCount = 0;
              dreqReset = true;
            }
            UpdateRequestsLocked();
          }, name: "DREQ")
        .WithReservedBits(4, 4)
        .WithFlag(8, FieldMode.Read, valueProviderCallback: _ => fifoCount == 0,
          name: "EMPTY")
        .WithFlag(9, FieldMode.Read, valueProviderCallback: _ => fifoCount == fifoSize,
          name: "FULL")
        .WithFlag(10, valueProviderCallback: _ => fifoUnderflowed,
          writeCallback: (_, value) =>
          {
            if (value)
            {
              fifoUnderflowed = false;
            }
            UpdateRequestsLocked();
          }, name: "UNDER")
        .WithFlag(11, valueProviderCallback: _ => fifoOverflowed,
          writeCallback: (_, value) =>
          {
            if (value)
            {
              fifoOverflowed = false;
            }
            UpdateRequestsLocked();
          }, name: "OVER")
        .WithReservedBits(12, 4)
        .WithValueField(16, 4, FieldMode.Read, valueProviderCallback: _ => (ulong)fifoCount, name: "LEVEL")
        .WithReservedBits(20, 4)
        .WithValueField(24, 4, valueProviderCallback: _ => fifoThreshold,
          writeCallback: (_, value) =>
          {
            fifoThreshold = (byte)value;
            if (dreqEnabled && fifoCount > 0)
            {
              dreqPulseCount++;
            }
            UpdateRequestsLocked();
          }, name: "THRESH")
        .WithReservedBits(28, 4);

      Registers.FIFO.Define(this)
        .WithValueField(0, 16, FieldMode.Read, valueProviderCallback: _ => ReadFifoLocked(true), name: "VAL_AND_ERR");

      Registers.DIV.Define(this)
        .WithValueField(0, 24, valueProviderCallback: _ => ((ulong)dividerIntegral << 8) | dividerFrac,
          writeCallback: (_, value) => WriteDividerLocked((uint)value), name: "DIV")
        .WithReservedBits(24, 8);

      Registers.INTR.Define(this)
        .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => fifoCount >= fifoThreshold,
          name: "FIFO")
        .WithReservedBits(1, 31);

      Registers.INTE.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoIrqEnabled,
          writeCallback: (_, value) =>
          {
            fifoIrqEnabled = value;
            UpdateRequestsLocked();
          }, name: "FIFO");

      Registers.INTF.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoIrqForced,
          writeCallback: (_, value) =>
          {
            fifoIrqForced = value;
            UpdateRequestsLocked();
          }, name: "FIFO");

      Registers.INTS.Define(this)
        .WithFlag(0, FieldMode.Read,
          valueProviderCallback: _ => fifoIrqForced || (fifoIrqEnabled && fifoCount >= fifoThreshold),
          name: "FIFO");
    }

    private enum Trigger
    {
      Nothing,
      StartOnce,
      StartMany
    };

    private enum Registers
    {
      CS = 0x00,
      RESULT = 0x04,
      FCS = 0x08,
      FIFO = 0x0c,
      DIV = 0x10,
      INTR = 0x14,
      INTE = 0x18,
      INTF = 0x1c,
      INTS = 0x20
    };

    public GPIO IRQ { get; }
    public GPIO DMARequest { get; }
    public IReadOnlyDictionary<int, IGPIO> Connections { get; }

    private const int DmaRequestLine = 0;
    private readonly byte selectedInputMask;
    private readonly ushort roundRobinMask;
    private readonly LimitTimer eventTimer;

    private bool dreqEnabled;
    private ulong totalSamples;
    private bool dreqThresholdWarningLogged;
    private bool enabled;
    private bool temperatureSensorEnabled;
    private bool ready;
    private Trigger trigger;
    private bool error;
    private bool errorSticky;
    private byte selectedInput;
    private ushort roundRobinChannels;
    private ushort conversionResult;

    private ushort[] fifo;
    private int fifoRead;
    private int fifoWrite;
    private int fifoCount;
    private const int fifoSize = 8;
    private bool fifoEnabled;
    private bool fifoShift;
    private bool fifoError;
    private byte fifoThreshold;
    private bool fifoUnderflowed;
    private bool fifoOverflowed;

    private ushort dividerIntegral;
    private byte dividerFrac;

    private bool fifoIrqEnabled;
    private bool fifoIrqForced;

    private const int channelsCount = 5;
    private SensorSamplesFifo<ScalarSample>[] sampleProvider;
    private ScalarSample[] defaultSample;
    private RESDStream<VoltageSample>[] resdStream;
    private double onboardTemperature = 25.5;

    private const ulong sampleTime = 96;
    private ulong clockFrequency;
    private ulong lastSyncNs;
    private ulong currentCycle;
    private ulong cycleRemainder; // part of a cycle, in 1/10^9
    private bool converting;
    private byte conversionInput;
    private ulong conversionEndCycle;
    private ulong lastConversionStartCycle;
    private bool haveLastConversionStart;
    private ulong dividerWriteCycle;
    private ulong dividerTicks;
    private ulong nextTickCycle;

    private volatile bool irqDirty;
    private bool irqValue;
    private volatile int dreqPulseCount;
    private volatile bool dreqReset;
    private ulong scheduledCycle;
    private bool timerScheduled;
  }
}
