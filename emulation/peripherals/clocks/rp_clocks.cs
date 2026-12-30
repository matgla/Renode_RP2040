/**
 * rp_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock tree view used by peripherals shared between RP2040 and RP2350.
    // Callbacks receive the new frequency in Hz.
    public interface IRPClocks : IPeripheral
    {
        ulong SystemClockFrequency { get; }
        ulong PeripheralClockFrequency { get; }
        ulong ReferenceClockFrequency { get; }
        ulong AdcClockFrequency { get; }
        ulong UsbClockFrequency { get; }

        void OnSystemClockChange(Action<long> action);
        void OnRefClockChange(Action<long> action);
        void OnPeripheralChange(Action<long> action);
        void OnAdcChange(Action<long> action);
        void OnUsbChange(Action<long> action);
    }
}
