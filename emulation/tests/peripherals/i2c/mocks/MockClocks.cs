/**
 * MockClocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Clocks
{
    /// <summary>
    /// Mock clocks implementation for unit testing I2C peripheral.
    /// Provides configurable clock frequencies without full clock tree simulation.
    /// </summary>
    public class MockClocks : IRPClocks
    {
        public MockClocks()
        {
            // Set default frequencies for testing
            SystemClockFrequency = 125000000;      // 125 MHz
            PeripheralClockFrequency = 125000000;  // 125 MHz
            ReferenceClockFrequency = 12000000;    // 12 MHz
            UsbClockFrequency = 48000000;          // 48 MHz
            AdcClockFrequency = 48000000;          // 48 MHz
            RtcClockFrequency = 46875;             // 46875 Hz
        }

        /// <summary>
        /// Allows tests to set a specific peripheral clock frequency.
        /// </summary>
        public void SetPeripheralClockFrequency(uint frequency)
        {
            PeripheralClockFrequency = frequency;
        }

        /// <summary>
        /// Allows tests to set a specific system clock frequency.
        /// </summary>
        public void SetSystemClockFrequency(uint frequency)
        {
            SystemClockFrequency = frequency;
        }

        public void Reset()
        {
        }

        // Frequencies do not change behind a peripheral's back in unit tests
        public void OnSystemClockChange(Action<long> action) { }
        public void OnRefClockChange(Action<long> action) { }
        public void OnPeripheralChange(Action<long> action) { }
        public void OnAdcChange(Action<long> action) { }
        public void OnUsbChange(Action<long> action) { }

        public ulong SystemClockFrequency { get; private set; }
        public ulong PeripheralClockFrequency { get; private set; }
        public ulong ReferenceClockFrequency { get; private set; }
        public ulong UsbClockFrequency { get; private set; }
        public ulong AdcClockFrequency { get; private set; }
        public ulong RtcClockFrequency { get; private set; }
    }
}
