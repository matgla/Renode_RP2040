/**
 * ExternalsTests.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using Antmicro.Renode.Peripherals.I2C;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.I2C
{
    public class ExternalsTests
    {
        [Theory]
        [InlineData(-20.0, 1013.25)]
        [InlineData(0.0, 400.0)]
        [InlineData(25.0, 1013.25)]
        [InlineData(31.5, 1013.0)]
        [InlineData(60.0, 1080.0)]
        public void BMP280_RegistersGiveTheConfiguredValues(double celsius, double hpa)
        {
            var sensor = new BMP280();
            sensor.SetTemperatureCelsius(celsius);
            sensor.SetPressureHpa(hpa);

            // floating point formulas of the datasheet, section 8.1
            double raw = sensor.GetRawTemperature();
            var v1 = (raw / 16384 - sensor.GetCalibT1() / 1024.0) * sensor.GetCalibT2();
            var d = raw / 131072 - sensor.GetCalibT1() / 8192.0;
            var fine = v1 + d * d * sensor.GetCalibT3();
            Assert.InRange(fine / 5120, celsius - 0.05, celsius + 0.05);

            v1 = fine / 2 - 64000;
            var v2 = v1 * v1 * sensor.GetCalibP6() / 32768 + v1 * sensor.GetCalibP5() * 2;
            v2 = v2 / 4 + sensor.GetCalibP4() * 65536.0;
            v1 = (sensor.GetCalibP3() * v1 * v1 / 524288 + sensor.GetCalibP2() * v1) / 524288;
            v1 = (1 + v1 / 32768) * sensor.GetCalibP1();
            var p = (1048576.0 - sensor.GetRawPressure() - v2 / 4096) * 6250 / v1;
            p += (sensor.GetCalibP9() * p * p / 2147483648.0 + p * sensor.GetCalibP8() / 32768 + sensor.GetCalibP7()) / 16;
            Assert.InRange(p / 100, hpa - 0.5, hpa + 0.5);
        }

        [Fact]
        public void BMP280_SoftResetKeepsTheMeasuredValues()
        {
            var sensor = new BMP280();
            sensor.SetTemperatureCelsius(40.0);
            sensor.SetPressureHpa(900.0);
            var temperature = sensor.GetRawTemperature();
            var pressure = sensor.GetRawPressure();
            sensor.Write(new byte[] { 0xE0, 0xB6 });
            Assert.Equal(temperature, sensor.GetRawTemperature());
            Assert.Equal(pressure, sensor.GetRawPressure());
        }

        [Fact]
        public void MPU6050_DeviceResetKeepsTheMeasuredValues()
        {
            var sensor = new MPU6050();
            sensor.SetAcceleration(1, 2, 16384);
            sensor.SetGyro(4, 5, 6);
            sensor.SetTemperature(40.0f);
            sensor.Write(new byte[] { 0x6B, 0x80 });
            Assert.True(sensor.IsSleeping());
            Assert.Equal(16384, sensor.GetAccelZ());
            Assert.Equal(5, sensor.GetGyroY());
            Assert.Equal(40.0f, sensor.GetTemperature());
        }

        [Fact]
        public void MPL3115A2_SoftResetKeepsTheMeasuredValues()
        {
            var sensor = new MPL3115A2();
            sensor.SetData(120.5f, 18.25f);
            sensor.Write(new byte[] { 0x26, 0x04 });
            Assert.Equal(120.5f, sensor.GetAltitude());
            Assert.Equal(18.25f, sensor.GetTemperature());
        }

        [Fact]
        public void HT16K33_OnlyTheFirstByteOfATransactionIsACommand()
        {
            var display = new HT16K33();
            void Send(params byte[] data)
            {
                display.Write(data);
                display.FinishTransmission();
            }

            Send(0x21);
            Send(0x81 | 0x04);
            Send(0xE7);
            // letter A, X and Y on digits 0, 1 and 2: these bytes look like commands
            Send(0x00, 0xF7, 0x00);
            Send(0x02, 0x00, 0x2D);
            Send(0x04, 0x21, 0xE5);
            Assert.Equal(new byte[] { 0xF7, 0x00, 0x00, 0x2D, 0x21, 0xE5, 0x00 }, Enumerable.Range(0, 7).Select(display.GetRowData));
            Assert.True(display.IsDisplayEnabled);
            Assert.Equal(HT16K33.BlinkRate.Hz1, display.CurrentBlinkRate);
            Assert.Equal(7, display.CurrentDimmingLevel);

            // the controller may pass one transaction in parts, and a read follows in another one
            display.Write(new byte[] { 0x06 });
            display.Write(new byte[] { 0x80 });
            display.FinishTransmission();
            Send(0x06);
            Assert.Equal(new byte[] { 0x80 }, display.Read());
        }

        [Fact]
        public void LCD1602_ShowsTextSentThroughTheBackpack()
        {
            var lcd = new LCD1602_I2C();
            void Pulse(int value)
            {
                lcd.Write(new[] { (byte)(value | 0x0C) });
                lcd.Write(new[] { (byte)(value | 0x08) });
            }
            void Send(int value, bool data)
            {
                Pulse((value & 0xF0) | (data ? 1 : 0));
                Pulse(((value << 4) & 0xF0) | (data ? 1 : 0));
            }

            // initialization by instruction: three times 8-bit, then the 4-bit interface
            foreach (var nibble in new[] { 0x30, 0x30, 0x30, 0x20 })
            {
                Pulse(nibble);
            }
            foreach (var command in new[] { 0x28, 0x0C, 0x01, 0x06, 0x80 | 0x43 })
            {
                Send(command, false);
            }
            foreach (var c in "Hi!")
            {
                Send(c, true);
            }

            Assert.True(lcd.IsDisplayEnabled);
            Assert.True(lcd.IsBacklightOn);
            Assert.Equal(new string(' ', 16), lcd.GetLine(0));
            Assert.Equal("   Hi!          ", lcd.GetLine(1));

            // the shape of the user-defined character 1, then this character in the first line
            Send(0x40 | 8, false);
            foreach (var row in new[] { 0xFF, 0x11, 0x0A, 0x04, 0, 0, 0, 0x1F })
            {
                Send(row, true);
            }
            Send(0x80, false);
            Send(1, true);
            Assert.Equal(new byte[] { 0x1F, 0x11, 0x0A, 0x04, 0, 0, 0, 0x1F }, lcd.GetCustomCharacters().Skip(8).Take(8));
            Assert.Equal('\x01', lcd.GetLine(0)[0]);
        }
    }
}
