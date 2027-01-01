/**
 * rp2040_adc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using System.Collections.Generic;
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
using Antmicro.Renode.Utilities.RESD;

namespace Antmicro.Renode.Peripherals.Analog
{
  public class RP2040ADC : RP2040PeripheralBase
  {
    public RP2040ADC(IMachine machine, IRPClocks clocks, RP2040Pads pads, ulong address) : base(machine, address)
    {
      this.fifo = new CircularBuffer<ushort>(fifoSize);
      this.sampleProvider = new SensorSamplesFifo<ScalarSample>[channelsCount];
      this.resdStream = new RESDStream<VoltageSample>[channelsCount];
      this.defaultSample = new ScalarSample[channelsCount];
      for (int channel = 0; channel < channelsCount; ++channel)
      {
        sampleProvider[channel] = new SensorSamplesFifo<ScalarSample>();
        resdStream[channel] = null;
        defaultSample[channel] = new ScalarSample(0);
      }
      clocks.OnAdcChange(UpdateFrequency);
      this.samplingThread = machine.ObtainManagedThread(Sample, 1);
      this.samplingThread.Stop();
      this.pads = pads;
      this.IRQ = new GPIO();
      this.DMARequest = new GPIO();
      DefineRegisters();
      Reset();
    }

    public void FeedVoltageSampleToChannel(int channel, string path)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      sampleProvider[channel].FeedSamplesFromFile(path);
    }

    public void SetOnboardTemperature(double temperature)
    {
      onboardTemperature = temperature;
    }

    public void SetDefaultVoltageOnChannel(int channel, double voltage)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      var sample = new ScalarSample((decimal)voltage);
      defaultSample[channel] = sample;
    }
    public void FeedVoltageSampleToChannel(int channel, decimal valueInV, uint repeat)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }
      var sample = new ScalarSample(valueInV);
      for (int i = 0; i < repeat; ++i)
      {
        sampleProvider[channel].FeedSample(sample);
      }
    }

    public void FeedVoltageSampleToChannel(int channel, decimal startValueInV, decimal stepDeltaInV, uint repeatSample, uint numberOfSamples)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        this.Log(LogLevel.Error, "Provided sample for non-existing channel: " + channel);
        return;
      }

      for (uint i = 0; i < numberOfSamples; ++i)
      {
        FeedVoltageSampleToChannel(channel, startValueInV + i * stepDeltaInV, repeatSample);
      }
    }

    public void FeedSamplesFromRESD(ReadFilePath filePath, uint channel, uint resdChannel = 0,
        RESDStreamSampleOffset sampleOffsetType = RESDStreamSampleOffset.Specified, long sampleOffsetTime = 0)
    {
      if (channel < 0 || channel >= channelsCount)
      {
        return;
      }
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
    }

    public override void Reset()
    {
      dreqEnabled = false;
      state = State.Waiting;
      time = 0;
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
      fifoOverflowed = false;
      fifoUnderflowed = false;
      fifo.Clear();

      dividerIntegral = 0;
      dividerFrac = 0;

      fifoIrqEnabled = false;
      fifoIrqForced = false;
      running = false;
      samplingThread.Stop();

      onboardTemperature = 25.5;
      UpdateInterrupt();
    }

    private void Sample()
    {
      switch (state)
      {
        case State.Waiting:
          {
            ScheduleNext();
            return;
          }
        case State.Delay:
          {
            time += 1;
            if (time >= dividerIntegral + (decimal)dividerFrac / 256)
            {
              time = 1;
              state = State.Sampling;
            }
            return;
          }
        case State.Sampling:
          {
            time += 1;
            if (time >= (sampleTime - 1))
            {
              state = State.SamplingDone;
            }
            return;
          }
        case State.SamplingDone:
          {
            conversionResult = GetSampleFromChannel(selectedInput);
            if (fifoEnabled)
            {
              if (fifo.Count == fifoSize)
              {
                fifoOverflowed = true;
              }
              else
              {
                if (fifoShift)
                {
                  fifo.Enqueue((ushort)((int)conversionResult >> 4));
                }
                else
                {
                  fifo.Enqueue(conversionResult);
                }
              }

              UpdateInterrupt();
              if (dreqEnabled)
              {
                DMARequest.Blink();
              }
            }
            IterateInput();
            if (trigger == Trigger.StartOnce)
            {
              samplingThread.Stop();
              trigger = Trigger.Nothing;
              ready = true;
              running = false;
              state = State.Waiting;
            }
            else
            {
              ScheduleNext();
            }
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
        return !temperatureSensorEnabled ? (ushort)0 : (ushort)Math.Round(((double)voltage / this.pads.PadsVoltage * ((1 << 12))));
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
      else
      {
        if (resdStream[channel].TryGetCurrentSample(this, (s) => s.Voltage, out var voltage, out _) == RESDStreamStatus.OK)
        {
          sample = (double)voltage / 1000000;
        }
      }
      ushort ret = (ushort)Math.Round(((double)sample / this.pads.PadsVoltage * ((1 << 12) - 1)));
      return ret;
    }

    private void ScheduleNext()
    {
      if (trigger == Trigger.Nothing)
      {
        return;
      }
      ready = false;
      if (dividerFrac != 0 || dividerIntegral != 0)
      {
        if (time < dividerIntegral + (decimal)dividerFrac / 256)
        {
          state = State.Delay;
          return;
        }
        // DIV is not longer than the time already spent: start the next conversion at once
      }
      time = 1;
      state = State.Sampling;
    }

    // AINSEL moves to the next input selected in RROBIN after every conversion
    private void IterateInput()
    {
      if (roundRobinChannels != 0)
      {
        byte firstChannel = channelsCount + 1;
        byte lastChannel = 0;
        for (byte i = 0; i < channelsCount; ++i)
        {
          if (BitHelper.IsBitSet(roundRobinChannels, i))
          {
            if (firstChannel > channelsCount)
            {
              firstChannel = i;
            }
            lastChannel = i;
          }
        }

        if (selectedInput >= lastChannel)
        {
          selectedInput = firstChannel;
          return;
        }

        for (byte c = (byte)(selectedInput + 1); c < channelsCount; ++c)
        {
          if (BitHelper.IsBitSet(roundRobinChannels, c))
          {
            selectedInput = c;
            return;
          }
        }
      }
    }

    private bool FifoReachedThreshold => fifo.Count >= fifoThreshold;

    private bool InterruptStatus => fifoIrqForced || (fifoIrqEnabled && FifoReachedThreshold);

    private void UpdateInterrupt()
    {
      IRQ.Set(InterruptStatus);
    }

    private void UpdateFrequency(long frequency)
    {
      uint newFrequency = (uint)frequency;
      if (newFrequency == clockFrequency)
      {
        return;
      }
      clockFrequency = newFrequency;
      samplingThread.Stop();
      if (newFrequency == 0)
      {
        // Clock stopped: pause conversions, keeping enabled and trigger
        // so a later frequency resumes them. Do not set the thread
        // frequency to 0.
        running = false;
        return;
      }
      samplingThread.Frequency = newFrequency;
      // Stop() leaves running set; clear it so Start() restarts the
      // thread at the new frequency.
      running = false;
      Start();
    }

    private void Start()
    {
      if (enabled && !running && clockFrequency != 0 && (trigger != Trigger.Nothing))
      {
        state = State.Waiting;
        samplingThread.Start();
        running = true;
      }
    }

    private void DefineRegisters()
    {
      Registers.CS.Define(this)
        .WithFlag(0, valueProviderCallback: _ => enabled,
          writeCallback: (_, value) =>
          {
            enabled = value;
            if (trigger == Trigger.Nothing)
            {
              ready = true;
            }
            Start();
          },
          name: "EN")
        .WithFlag(1, valueProviderCallback: _ => temperatureSensorEnabled,
          writeCallback: (_, value) => temperatureSensorEnabled = value,
          name: "TS_EN")
        .WithFlag(2, valueProviderCallback: _ => trigger == Trigger.StartOnce,
          writeCallback: (_, value) =>
          {
            if (trigger == Trigger.StartMany)
            {
              return;
            }
            if (value)
            {
              trigger = Trigger.StartOnce;
              ready = false;
              Start();
            }
          }, name: "START_ONCE")
        .WithFlag(3, valueProviderCallback: _ => trigger == Trigger.StartMany,
          writeCallback: (_, value) =>
          {
            Trigger n = value ? Trigger.StartMany : Trigger.Nothing;
            if (trigger == n || (!value && trigger == Trigger.StartOnce))
            {
              return;
            }
            trigger = n;
            if (trigger == Trigger.Nothing)
            {
              running = false;
              ready = true;
              samplingThread.Stop();
            }
            else
            {
              Start();
            }
          },
          name: "START_MANY")
        .WithReservedBits(4, 4)
        .WithFlag(8, FieldMode.Read, valueProviderCallback: _ => ready, name: "READY")
        .WithFlag(9, FieldMode.Read, valueProviderCallback: _ => error, name: "ERR")
        .WithFlag(10, valueProviderCallback: _ => errorSticky,
          writeCallback: (_, value) => errorSticky = false, name: "ERR_STICKY")
        .WithReservedBits(11, 1)
        .WithValueField(12, 3, valueProviderCallback: _ => selectedInput,
          writeCallback: (_, value) => selectedInput = (byte)value,
          name: "AINSEL")
        .WithReservedBits(15, 1)
        .WithValueField(16, 5, valueProviderCallback: _ => roundRobinChannels,
          writeCallback: (_, value) => roundRobinChannels = (byte)value,
          name: "RROBIN")
        .WithReservedBits(21, 11);

      Registers.RESULT.Define(this)
        .WithValueField(0, 12, FieldMode.Read,
          valueProviderCallback: _ =>
          {
            return conversionResult;
          },
          name: "RESULT");

      Registers.FCS.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoEnabled,
          writeCallback: (_, value) => fifoEnabled = value,
          name: "EN")
        .WithFlag(1, valueProviderCallback: _ => fifoShift,
          writeCallback: (_, value) => fifoShift = value,
          name: "SHIFT")
        .WithFlag(2, valueProviderCallback: _ => fifoError,
          writeCallback: (_, value) => fifoError = value,
          name: "ERR")
        .WithFlag(3, valueProviderCallback: _ => dreqEnabled,
          writeCallback: (_, value) => dreqEnabled = value,
          name: "DREQ")
        .WithReservedBits(4, 4)
        .WithFlag(8, FieldMode.Read, valueProviderCallback: _ => fifo.Count == 0,
          name: "EMPTY")
        .WithFlag(9, FieldMode.Read, valueProviderCallback: _ => fifo.Count == fifoSize,
          name: "FULL")
        .WithFlag(10, valueProviderCallback: _ => fifoUnderflowed,
          writeCallback: (_, value) => fifoUnderflowed = value ? false : fifoUnderflowed,
          name: "UNDER")
        .WithFlag(11, valueProviderCallback: _ => fifoOverflowed,
          writeCallback: (_, value) => fifoOverflowed = value ? false : fifoOverflowed,
          name: "OVER")
        .WithReservedBits(12, 4)
        .WithValueField(16, 4, FieldMode.Read, valueProviderCallback: _ => (ulong)fifo.Count, name: "LEVEL")
        .WithReservedBits(20, 4)
        .WithValueField(24, 4, valueProviderCallback: _ => fifoThreshold,
          writeCallback: (_, value) => fifoThreshold = (byte)value,
          name: "THRESH")
        .WithReservedBits(28, 4)
        .WithWriteCallback((_, __) => UpdateInterrupt());

      Registers.FIFO.Define(this)
        .WithValueField(0, 16, valueProviderCallback: _ =>
        {
          ushort ret = 0;
          if (!fifo.TryDequeue(out ret))
          {
            fifoUnderflowed = true;
          }
          UpdateInterrupt();
          return ret;
        }, name: "VAL_AND_ERR");

      Registers.DIV.Define(this)
        .WithValueField(0, 8, valueProviderCallback: _ => dividerFrac,
          writeCallback: (_, value) =>
          {
            dividerFrac = (byte)value;
            if (value != 0)
            {
              Start();
            }
          }, name: "FRAC")
        .WithValueField(8, 16, valueProviderCallback: _ => dividerIntegral,
          writeCallback: (_, value) =>
          {
            dividerIntegral = (ushort)value;
            if (value != 0)
            {
              Start();
            }
          }, name: "INT")
        .WithReservedBits(24, 8);

      Registers.INTR.Define(this)
        .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => FifoReachedThreshold,
          name: "FIFO")
        .WithReservedBits(1, 31);

      Registers.INTE.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoIrqEnabled,
          writeCallback: (_, value) => fifoIrqEnabled = value,
          name: "FIFO")
        .WithWriteCallback((_, __) => UpdateInterrupt());

      Registers.INTF.Define(this)
        .WithFlag(0, valueProviderCallback: _ => fifoIrqForced,
          writeCallback: (_, value) => fifoIrqForced = value,
          name: "FIFO")
        .WithWriteCallback((_, __) => UpdateInterrupt());

      Registers.INTS.Define(this)
        .WithFlag(0, FieldMode.Read,
          valueProviderCallback: _ => InterruptStatus,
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


    private bool dreqEnabled;
    private bool enabled;
    private bool temperatureSensorEnabled;
    private bool ready;
    private Trigger trigger;
    private bool error;
    private bool errorSticky;
    private byte selectedInput;
    private byte roundRobinChannels;
    private ushort conversionResult;

    private CircularBuffer<ushort> fifo;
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
    private readonly IManagedThread samplingThread;
    // Frequency of clk_adc as last reported by the clocks; 1 matches the
    // thread's initial frequency before the first report.
    private uint clockFrequency = 1;

    private const int sampleTime = 96; // in cycles

    private enum State
    {
      Waiting,
      Sampling,
      SamplingDone,
      Delay
    };
    private State state;
    private int time;
    private RP2040Pads pads;
    private bool running;
    private RESDStream<VoltageSample>[] resdStream;
    private double onboardTemperature;
  }
}
