/**
 * I2CTestBase.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Clocks;
using Antmicro.Renode.Peripherals.I2C;
using Antmicro.Renode.Time;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.I2C
{
    /// <summary>
    /// Base class for I2C peripheral unit tests.
    /// Runs the real RP2040I2C with the real RP2040GPIO on a Renode machine without CPUs; only the
    /// clocks and the devices on the I2C bus are mocked.
    /// </summary>
    [Collection("Renode machine")]
    public abstract class I2CTestBase : IDisposable
    {
        protected Machine Machine { get; private set; }
        protected RP2040GPIO Gpio { get; private set; }
        protected MockClocks Clocks { get; private set; }
        protected RP2040I2C I2C { get; private set; }
        protected int I2CId { get; private set; }

        /// <summary>
        /// Creates a fresh I2C peripheral instance for each test.
        /// </summary>
        protected void InitializeI2C(int i2cId = 0)
        {
            I2CId = i2cId;
            Machine = new Machine();
            Gpio = new RP2040GPIO(Machine, 30, 2, GpioAddress);
            Clocks = new MockClocks();
            I2C = new RP2040I2C(Machine, Gpio, i2cId, Clocks, i2cId == 0 ? I2C0Address : I2C1Address);
            // Devices can be attached only to a controller that is registered in the machine
            Machine.SystemBus.Register(I2C, new BusRangeRegistration(i2cId == 0 ? I2C0Address : I2C1Address, 0x1000));
        }

        /// <summary>
        /// Configures GPIO pins for I2C function.
        /// </summary>
        protected void ConfigureI2CPins(int sdaPin = 0, int sclPin = 1)
        {
            // GPIOx_CTRL.FUNCSEL
            Gpio.WriteDoubleWord(sdaPin * 8 + 4, FunctionSelectI2C);
            Gpio.WriteDoubleWord(sclPin * 8 + 4, FunctionSelectI2C);
        }

        /// <summary>
        /// Unmasks only the given interrupts in IC_INTR_MASK (active low: 0 masks an interrupt, 1 unmasks it).
        /// </summary>
        protected void UnmaskOnly(uint interrupts)
        {
            I2C.WriteDoubleWord(0x30, interrupts);
        }

        /// <summary>
        /// Enables the I2C peripheral in master mode.
        /// </summary>
        protected void EnableI2C()
        {
            // IC_CON: Master mode (bit 0), speed = fast mode (bits 1-2 = 2), slave disable (bit 6)
            I2C.WriteDoubleWord(0x00, 0x00000065);
            // IC_ENABLE: Enable I2C
            I2C.WriteDoubleWord(0x6C, 0x00000001);
        }

        /// <summary>
        /// Sets the target address for I2C communication.
        /// </summary>
        protected void SetTargetAddress(byte address)
        {
            // IC_TAR: Set target address. It can be written only while the controller is disabled
            var enable = I2C.ReadDoubleWord(0x6C);
            I2C.WriteDoubleWord(0x6C, 0);
            I2C.WriteDoubleWord(0x04, (uint)address);
            I2C.WriteDoubleWord(0x6C, enable);
        }

        /// <summary>
        /// Writes data to the I2C data/command register and, if not told otherwise, waits until it is transferred.
        /// </summary>
        protected void WriteDataCommand(byte data, bool stop = false, bool read = false, bool restart = false, bool wait = true)
        {
            uint value = data;
            if (stop) value |= 0x200;      // STOP bit
            if (read) value |= 0x100;      // READ bit (CMD)
            if (restart) value |= 0x400;   // RESTART bit

            I2C.WriteDoubleWord(0x10, value);
            if (wait) WaitForTransfer();
        }

        /// <summary>
        /// Lets enough virtual time pass for all commands in a full TX FIFO.
        /// </summary>
        protected void WaitForTransfer()
        {
            ((BaseClockSource)Machine.ClockSource).Advance(TimeInterval.FromMilliseconds(2));
        }

        /// <summary>
        /// Registers a mock I2C device at the specified address.
        /// </summary>
        protected MockI2CDevice RegisterMockDevice(byte address)
        {
            var device = new MockI2CDevice(address);
            I2C.Register(device, new NumberRegistrationPoint<int>(address));
            return device;
        }

        /// <summary>
        /// Asserts that a register read returns the expected value.
        /// </summary>
        protected void AssertRegisterValue(long offset, uint expected, string message = null)
        {
            var actual = I2C.ReadDoubleWord(offset);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Asserts that the IRQ signal is set.
        /// </summary>
        protected void AssertIrqSet()
        {
            Assert.True(I2C.IRQ.IsSet, "Expected IRQ to be set");
        }

        /// <summary>
        /// Asserts that the IRQ signal is not set.
        /// </summary>
        protected void AssertIrqNotSet()
        {
            Assert.False(I2C.IRQ.IsSet, "Expected IRQ to not be set");
        }

        /// <summary>
        /// Disposes test resources.
        /// </summary>
        public virtual void Dispose()
        {
            Machine?.Dispose();
        }

        protected const uint RX_UNDER = 1 << 0;
        protected const uint RX_OVER = 1 << 1;
        protected const uint RX_FULL = 1 << 2;
        protected const uint TX_OVER = 1 << 3;
        protected const uint TX_EMPTY = 1 << 4;
        protected const uint RD_REQ = 1 << 5;
        protected const uint TX_ABRT = 1 << 6;
        protected const uint RX_DONE = 1 << 7;
        protected const uint ACTIVITY = 1 << 8;
        protected const uint STOP_DET = 1 << 9;
        protected const uint START_DET = 1 << 10;

        private const ulong GpioAddress = 0x40014000;
        private const ulong I2C0Address = 0x40044000;
        private const ulong I2C1Address = 0x40048000;
        private const uint FunctionSelectI2C = 3;
    }
}
