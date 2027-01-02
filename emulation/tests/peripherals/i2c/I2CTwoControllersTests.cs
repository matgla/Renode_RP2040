/**
 * I2CTwoControllersTests.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.Clocks;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.I2C;
using Antmicro.Renode.Time;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.I2C
{
    /// <summary>
    /// I2C0 as the master and I2C1 as the slave, wired to each other. The expected values were read on a Raspberry Pi Pico 2
    /// (tests/hardware/i2c_questions), the ones of the aliases, of ABORT with a held read and of a slave disabled during a read request on
    /// the RP2350B boards of the rig. Flags, Status and Levels hold the slave in the upper and the master in the lower half.
    /// </summary>
    [Collection("Renode machine")]
    public class I2CTwoControllersTests : IDisposable
    {
        public I2CTwoControllersTests()
        {
            machine = new Machine();
            var gpio = new RP2350GPIO(machine, 48, 2, 0x40028000);
            var clocks = new MockClocks();
            master = new RP2350I2C(machine, gpio, 0, clocks, 0x40090000);
            slave = new RP2350I2C(machine, gpio, 1, clocks, 0x40098000);
            machine.SystemBus.Register(master, new BusRangeRegistration(0x40090000, 0x1000));
            machine.SystemBus.Register(slave, new BusRangeRegistration(0x40098000, 0x1000));
            slave.WiredTo = master;
        }

        public void Dispose()
        {
            machine.Dispose();
        }

        [Fact]
        public void IdleControllers()
        {
            Setup();
            AssertState(0x00100010, 0x00060006, 0);
        }

        [Fact]
        public void NobodyAnswers_AbortsAndHoldsTheFifoEmpty()
        {
            Setup(target: 0x23);
            Command(1);
            Command(2);
            Command(3 | Stop);
            Assert.Equal(3u, Levels);
            Wait(4);
            AssertState(0x07100750, 0x00060006, 0);
            Assert.Equal(0x01000001u, master.ReadDoubleWord(AbortSource));
            Command(4 | Stop);
            Assert.Equal(0u, Levels);
            master.ReadDoubleWord(ClearAbort);
            Assert.Equal(0x07100710u, Flags);
            Assert.Equal(0x01000000u, master.ReadDoubleWord(AbortSource));
        }

        [Fact]
        public void MasterHoldsTheBusWithoutStop()
        {
            Setup();
            Command(0xa1);
            Wait(3);
            AssertState(0x05140510, 0x004f0027, 0x01000000);
            Command(0xa2);
            Wait(2);
            Assert.Equal(0x02000000u, Levels);
            Command(0xa3 | Stop);
            Wait(2);
            AssertState(0x07140710, 0x000e0006, 0x03000000);
            Assert.Equal(0x8a1u, slave.ReadDoubleWord(Data));
            Assert.Equal(0xa2u, slave.ReadDoubleWord(Data));
            Assert.Equal(0xa3u, slave.ReadDoubleWord(Data));
            master.ReadDoubleWord(ClearAll);
            slave.ReadDoubleWord(ClearAll);
            Assert.Equal(0x00100010u, Flags);
        }

        [Fact]
        public void Restart_IsSeenByTheAddressedSlave()
        {
            Setup();
            Command(0xa1);
            Command(0xa2 | Restart | Stop);
            Wait(5);
            Assert.Equal(0x17140710u, Flags);
            Assert.Equal(0x8a1u, slave.ReadDoubleWord(Data));
            Assert.Equal(0x8a2u, slave.ReadDoubleWord(Data));
        }

        [Theory]
        [InlineData(0x23u, 0x05100750u)]
        [InlineData(0x17u, 0x07140710u)]
        public void StopDetIfAddressed(uint target, uint flags)
        {
            Setup(slaveControl: SlaveControl | 0x80, target: target);
            Command(1 | Stop);
            Wait(3);
            Assert.Equal(flags, Flags);
        }

        [Fact]
        public void SlaveAnswersOnlyTheAddress()
        {
            Setup();
            slave.WriteDoubleWord(NackOnly, 1);
            Command(1);
            Command(2 | Stop);
            Wait(4);
            AssertState(0x07100750, 0x00060006, 0);
            Assert.Equal(0x00800008u, master.ReadDoubleWord(AbortSource));
        }

        [Theory]
        [InlineData(0u, 0x07160710u, 0x001e0006u, 0x10000000u, 0x0f100101u, 0x07130710u)]
        [InlineData(0x200u, 0x05140500u, 0x005f0023u, 0x10000001u, 0x0f101112u, 0x07100710u)]
        public void FullReceiveFifoOfTheSlave(uint hold, uint flags, uint status, uint levels, uint last, uint endFlags)
        {
            Setup(slaveControl: SlaveControl | hold);
            for (uint i = 1; i < 19; i++)
            {
                Command(i | (i == 18 ? Stop : 0));
                Wait(1);
            }
            Wait(3);
            AssertState(flags, status, levels);
            Assert.Equal(last, ReadAll(slave));
            Assert.Equal(endFlags, Flags);
        }

        [Fact]
        public void SlaveHoldsTheBusUntilItHasData()
        {
            Setup();
            Command(Read);
            Wait(3);
            AssertState(0x05300510, 0x00470027, 0);
            slave.ReadDoubleWord(ClearReadRequest);
            Wait(2);
            Assert.Equal(0x05100510u, Flags);
            slave.WriteDoubleWord(Data, 0xb1);
            Wait(2);
            AssertState(0x05100514, 0x0047002f, 0x00000100);
            Command(Read | Stop);
            Wait(1);
            Assert.Equal(0x05300514u, Flags);
            slave.WriteDoubleWord(Data, 0xb2);
            Wait(3);
            AssertState(0x07b00714, 0x0006000e, 0x00000200);
            Assert.Equal(0x8b1u, master.ReadDoubleWord(Data));
            Assert.Equal(0xb2u, master.ReadDoubleWord(Data));
        }

        [Fact]
        public void SlaveWritesBeforeTheRequest_WordIsLost()
        {
            Setup();
            slave.WriteDoubleWord(Data, 0xc1);
            Assert.Equal(0x00500010u, Flags);
            Assert.Equal(0x00800800u, slave.ReadDoubleWord(AbortSource));
            Command(Read | Stop);
            Wait(3);
            AssertState(0x05700510, 0x00470027, 0);
            slave.WriteDoubleWord(Data, 0xc2);
            Assert.Equal(0u, Levels);
            slave.ReadDoubleWord(ClearAbort);
            slave.WriteDoubleWord(Data, 0xc3);
            slave.WriteDoubleWord(Data, 0xc4);
            slave.WriteDoubleWord(Data, 0xc5);
            Assert.Equal(0x00020000u, Levels);
            Wait(3);
            // Two words more than the master wanted
            AssertState(0x07f00714, 0x0006000e, 0x00000100);
            Assert.Equal(0x01002000u, slave.ReadDoubleWord(AbortSource));
            Assert.Equal(0x8c3u, master.ReadDoubleWord(Data));
        }

        [Fact]
        public void SlaveSendsSeveralWordsAfterOneRequest()
        {
            Setup();
            Command(Read);
            Command(Read);
            Command(Read | Stop);
            Wait(2);
            slave.ReadDoubleWord(ClearReadRequest);
            slave.WriteDoubleWord(Data, 0xd1);
            slave.WriteDoubleWord(Data, 0xd2);
            slave.WriteDoubleWord(Data, 0xd3);
            Wait(5);
            Assert.Equal(0x07900714u, Flags);
            Assert.Equal(0x00000300u, Levels);
        }

        [Theory]
        [InlineData(0x65u, 0x15340510u, 0x17b40714u)]
        [InlineData(0x45u, 0x07340710u, 0x07b40714u)]
        public void DirectionChange_WithAndWithoutRestart(uint control, uint requestFlags, uint endFlags)
        {
            Setup(masterControl: control);
            Command(0xe1);
            Command(Read | Stop);
            Wait(5);
            Assert.Equal(requestFlags, Flags);
            slave.WriteDoubleWord(Data, 0xe2);
            Wait(3);
            Assert.Equal(endFlags, Flags);
            Assert.Equal(0u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0x01000100u, Levels);
        }

        [Fact]
        public void SlaveWritesAReadCommand()
        {
            Setup();
            Command(Read | Stop);
            Wait(2);
            slave.WriteDoubleWord(Data, Read);
            Wait(3);
            Assert.Equal(0x05700510u, Flags);
            Assert.Equal(0x00808000u, slave.ReadDoubleWord(AbortSource));
        }

        [Theory]
        [InlineData(0u, 0x07b00716u, 0x0006001eu, 0x00001000u, 0x0f100101u)]
        [InlineData(0x200u, 0x05200504u, 0x0043003bu, 0x00021002u, 0x0f101112u)]
        public void FullReceiveFifoOfTheMaster(uint hold, uint flags, uint status, uint levels, uint last)
        {
            Setup(masterControl: MasterControl | hold);
            for (uint i = 1; i < 19; i++)
            {
                Command(Read | (i == 18 ? Stop : 0));
                Wait(2);
                slave.WriteDoubleWord(Data, i);
                Wait(2);
            }
            AssertState(flags, status, levels);
            Assert.Equal(last, ReadAll(master));
        }

        [Fact]
        public void Abort_OfAnIdleController()
        {
            Setup();
            master.WriteDoubleWord(Enable, 3);
            Assert.Equal(1u, master.ReadDoubleWord(Enable));
            Assert.Equal(0x00100050u, Flags);
        }

        [Fact]
        public void Abort_EndsThePresentByte()
        {
            Setup();
            Command(1);
            Command(2);
            Command(3);
            Wait(1);
            master.WriteDoubleWord(Enable, 3);
            Assert.Equal(3u, master.ReadDoubleWord(Enable));
            Wait(4);
            Assert.Equal(1u, master.ReadDoubleWord(Enable));
            AssertState(0x07140750, 0x000e0006, 0x01000000);
            Assert.Equal(0x01010000u, master.ReadDoubleWord(AbortSource));
        }

        [Fact]
        public void Abort_ReleasesTheHeldBus()
        {
            Setup();
            Command(1);
            Wait(3);
            master.WriteDoubleWord(Enable, 3);
            Wait(2);
            AssertState(0x07140750, 0x000e0006, 0x01000000);
            Assert.Equal(0x00010000u, master.ReadDoubleWord(AbortSource));
        }

        [Fact]
        public void Disable_WithoutStopKeepsTheBus()
        {
            Setup();
            Command(1);
            Wait(3);
            master.WriteDoubleWord(Enable, 0);
            Command(2 | Stop);
            Wait(3);
            Assert.Equal(1u, master.ReadDoubleWord(EnableStatus));
            AssertState(0x05140510, 0x004f0027, 0x01000000);
        }

        [Fact]
        public void Disable_WaitsForStop()
        {
            Setup();
            Command(1 | Stop);
            Wait(1);
            master.WriteDoubleWord(Enable, 0);
            Assert.Equal(1u, master.ReadDoubleWord(EnableStatus));
            Assert.Equal(0x00470027u, Status);
            Wait(3);
            Assert.Equal(0u, master.ReadDoubleWord(EnableStatus));
            AssertState(0x07140000, 0x000e0006, 0x01000000);
        }

        [Fact]
        public void Disable_OfTheSlaveBetweenTwoBytes()
        {
            Setup();
            Command(1);
            Wait(3);
            slave.WriteDoubleWord(Enable, 0);
            Assert.Equal(3u, slave.ReadDoubleWord(EnableStatus));
            Command(2 | Stop);
            Wait(3);
            Assert.Equal(6u, slave.ReadDoubleWord(EnableStatus));
            AssertState(0x00000750, 0x00060006, 0);
            Assert.Equal(8u, master.ReadDoubleWord(AbortSource));
        }

        [Fact]
        public void TenBitAddress()
        {
            Setup(MasterControl | 0x10, SlaveControl | 0x08, 0x2a5, 0x2a5);
            Command(0xf1 | Stop);
            Wait(5);
            Assert.Equal(0x07140710u, Flags);
            Assert.Equal(0x8f1u, slave.ReadDoubleWord(Data));
            Command(Read | Stop);
            Wait(6);
            Assert.Equal(0x17300710u, Flags);
            slave.WriteDoubleWord(Data, 0xf2);
            Wait(3);
            Assert.Equal(0x17b00714u, Flags);
            Assert.Equal(0x8f2u, master.ReadDoubleWord(Data));
        }

        [Theory]
        [InlineData(0x2a6u, 0x75u, 0u, 4u)]
        [InlineData(0x1a5u, 0x75u, 0u, 2u)]
        [InlineData(0x2a5u, 0x55u, Read, 0x400u)]
        public void TenBitAddress_Errors(uint target, uint control, uint command, uint source)
        {
            Setup(control, SlaveControl | 0x08, target, 0x2a5);
            Command(command | Stop);
            Wait(5);
            Assert.Equal(source, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0x07100750u, Flags);
        }

        [Theory]
        [InlineData(0u, 0u, 0x07100750u, 0x00800010u, 0u)]
        [InlineData(1u, 0u, 0x0f140710u, 0u, 0x855u)]
        [InlineData(1u, Read, 0x0f100750u, 0x00800020u, 0u)]
        public void GeneralCall(uint acknowledge, uint command, uint flags, uint source, uint data)
        {
            Setup(target: 0x817);
            slave.WriteDoubleWord(AcknowledgeGeneralCall, acknowledge);
            Command(0x55 | command | Stop);
            Wait(4);
            Assert.Equal(flags, Flags);
            Assert.Equal(source, master.ReadDoubleWord(AbortSource));
            Assert.Equal(data, slave.ReadDoubleWord(Data));
        }

        [Fact]
        public void StartByte()
        {
            Setup(target: 0xc17);
            Command(0x77 | Stop);
            Wait(4);
            Assert.Equal(0x07140710u, Flags);
            Assert.Equal(0u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0x01000000u, Levels);
        }

        [Fact]
        public void StartByte_NeedsRestart()
        {
            Setup(masterControl: 0x45, target: 0xc17);
            Command(0);
            Assert.Equal(0x00100050u, Flags);
            Assert.Equal(0x00800200u, master.ReadDoubleWord(AbortSource));
        }

        [Theory]
        [InlineData(0u, 0x00ffc007u)]
        [InlineData(0x100u, 0x00ff8007u)]
        public void TransmitEmpty(uint control, uint expected)
        {
            // Bit n: after command n, later after each half of a byte
            Setup(masterControl: 0x63 | control);
            master.WriteDoubleWord(0x3c, 2);
            var result = master.ReadDoubleWord(RawInterrupts) >> 4 & 1;
            for (uint i = 1; i < 7; i++)
            {
                Command(i | (i == 6 ? Stop : 0));
                result |= (master.ReadDoubleWord(RawInterrupts) >> 4 & 1) << (int)i;
            }
            Advance(4 * 1500);
            for (var i = 8; i < 24; i++)
            {
                Advance(11 * 1500);
                result |= (master.ReadDoubleWord(RawInterrupts) >> 4 & 1) << i;
            }
            Assert.Equal(expected, result);
        }

        [Fact]
        public void RegistersThatCanBeWrittenWhileEnabled()
        {
            Setup();
            var offsets = new uint[] { 0x00, 0x04, 0x08, 0x14, 0x18, 0x1c, 0x20, 0x30, 0x38, 0x3c, 0x7c, 0x84, 0x88, 0x8c, 0x90, 0x94, 0x98, 0xa0 };
            var changed = 0u;
            for (var i = 0; i < offsets.Length; i++)
            {
                var before = master.ReadDoubleWord(offsets[i]);
                master.WriteDoubleWord(offsets[i], before ^ 3);
                changed |= (master.ReadDoubleWord(offsets[i]) != before ? 1u : 0) << i;
            }
            Assert.Equal(0x17b80u, changed);
        }

        [Theory]
        [InlineData(0x00u, 0x3fdu, 0x04u)]
        [InlineData(0x04u, 0xfffu, 0u)]
        [InlineData(0x08u, 0x3ffu, 0u)]
        [InlineData(0x14u, 0xffffu, 6u)]
        [InlineData(0x18u, 0xffffu, 8u)]
        [InlineData(0x1cu, 0xffffu, 6u)]
        [InlineData(0x20u, 0xffffu, 8u)]
        [InlineData(0x30u, 0x1fffu, 0u)]
        [InlineData(0x38u, 0xfu, 0u)]
        [InlineData(0x3cu, 0xfu, 0u)]
        [InlineData(0x7cu, 0xffffffu, 0u)]
        [InlineData(0x84u, 1u, 0u)]
        [InlineData(0x88u, 3u, 0u)]
        [InlineData(0x8cu, 0u, 0u)]
        [InlineData(0x90u, 0u, 0u)]
        [InlineData(0x94u, 0xffu, 0u)]
        [InlineData(0x98u, 1u, 0u)]
        [InlineData(0xa0u, 0xffu, 1u)]
        public void RegisterLimits(uint offset, uint ones, uint zeros)
        {
            master.WriteDoubleWord(offset, 0xffffffff);
            Assert.Equal(ones, master.ReadDoubleWord(offset));
            master.WriteDoubleWord(offset, 0);
            Assert.Equal(zeros, master.ReadDoubleWord(offset));
        }

        [Theory]
        [InlineData(0xfu, 0xfu)]
        [InlineData(0x10u, 2u)]
        [InlineData(0x13u, 2u)]
        [InlineData(0x103u, 3u)]
        public void DmaLevels_IgnoreValuesThatDoNotFit(uint value, uint expected)
        {
            foreach (var offset in new uint[] { 0x8c, 0x90 })
            {
                master.WriteDoubleWord(offset, 2);
                master.WriteDoubleWord(offset, value);
                Assert.Equal(expected, master.ReadDoubleWord(offset));
            }
        }

        [Fact]
        public void DmaRequests_DoNotDependOnTheLevels()
        {
            Setup();
            master.WriteDoubleWord(0x8c, 0);
            slave.WriteDoubleWord(0x90, 7);
            master.WriteDoubleWord(0x88, 2);
            slave.WriteDoubleWord(0x88, 1);
            Assert.Equal(16, master.GetRequestLevel(0));
            Assert.Equal(0, slave.GetRequestLevel(1));
            Command(1);
            Command(2);
            Assert.Equal(14, master.GetRequestLevel(0));
            Wait(4);
            Assert.Equal(16, master.GetRequestLevel(0));
            Assert.Equal(2, slave.GetRequestLevel(1));
            master.WriteDoubleWord(Enable, 3); // the next disable needs STOP
            Wait(2);
            Assert.Equal(16, master.GetRequestLevel(0)); // TX_ABRT does not stop the requests
            master.WriteDoubleWord(Enable, 0);
            Assert.Equal(0, master.GetRequestLevel(0));
        }

        [Fact]
        public void SecondMaster_WaitsForTheBus()
        {
            Setup();
            var device = new MockI2CDevice(0x40);
            master.Register(device, new Core.Structure.NumberRegistrationPoint<int>(0x40));
            slave.WriteDoubleWord(Enable, 0);
            slave.WriteDoubleWord(Control, MasterControl);
            slave.WriteDoubleWord(Target, 0x40);
            slave.WriteDoubleWord(Enable, 1);
            master.WriteDoubleWord(Enable, 0);
            master.WriteDoubleWord(Target, 0x40);
            master.WriteDoubleWord(Enable, 1);
            Command(1);
            slave.WriteDoubleWord(Data, 3 | Stop);
            Wait(4);
            Assert.Equal(0x01u, slave.ReadDoubleWord(0x74));
            Command(2 | Stop);
            Wait(6);
            Assert.Equal(new byte[] { 1, 2, 3 }, device.GetReceivedData());
        }

        [Fact]
        public void ResetOfTheSlave_EndsTheReadWithOnes()
        {
            Setup();
            Command(Read | Stop);
            Wait(3);
            slave.ResetBlock();
            Wait(3);
            Assert.Equal(0x8ffu, master.ReadDoubleWord(Data));
            Assert.Equal(6u, master.ReadDoubleWord(StatusRegister));
        }

        // A write to an alias reads the register and writes the result back, with the side effects of the read: it takes a byte
        // from the RX FIFO. This slave is not asked for data, the written word is lost with ABRT_MASTER_DIS (and the RX FIFO with it)
        [Theory]
        [InlineData(XorAlias)]
        [InlineData(SetAlias)]
        [InlineData(ClearAlias)]
        public void AliasWrite_OfTheDataOfTheSlave(int alias)
        {
            Setup();
            Command(0x11);
            Command(0x12 | Stop);
            Wait(4);
            WriteAlias(slave, alias, Data, 0x33);
            Wait(1);
            Assert.Equal(0u, Levels);
            Assert.Equal(0x07500710u, Flags);
            Assert.Equal(0x00800800u, slave.ReadDoubleWord(AbortSource));
            Assert.Equal(0x811u, slave.ReadDoubleWord(Data));
            Assert.Equal(0u, slave.ReadDoubleWord(0x78));
        }

        [Theory]
        [InlineData(ClearAlias, 0xffffffffu, 0x800u)]
        [InlineData(SetAlias, Stop, 0x8a1u)]
        public void AliasWrite_OfTheDataOfTheMaster_SendsTheByteItHasRead(int alias, uint value, uint slaveData)
        {
            Setup();
            Command(Read);
            Command(Read | Stop);
            Wait(2);
            slave.ReadDoubleWord(ClearReadRequest);
            slave.WriteDoubleWord(Data, 0xa1);
            slave.WriteDoubleWord(Data, 0xa2);
            Wait(5);
            WriteAlias(master, alias, Data, value);
            Wait(4);
            Assert.Equal(0x01000100u, Levels);
            Assert.Equal(0x07940714u, Flags);
            Assert.Equal(slaveData, slave.ReadDoubleWord(Data));
            Assert.Equal(0xa2u, master.ReadDoubleWord(Data));
        }

        [Theory]
        [InlineData(XorAlias)]
        [InlineData(SetAlias)]
        [InlineData(ClearAlias)]
        public void AliasWrite_OfClearRegisters_Clears(int alias)
        {
            Setup(target: 0x23);
            Command(1 | Stop);
            Wait(4);
            WriteAlias(master, alias, ClearAbort, 0);
            Assert.Equal(0x07100710u, Flags);
            WriteAlias(master, alias, ClearAll, 0);
            Assert.Equal(0x07100010u, Flags);
        }

        [Fact]
        public void AliasRead_OfTheData_TakesAByte()
        {
            Setup();
            Command(0x11);
            Command(0x12 | Stop);
            Wait(4);
            Assert.Equal(0x811u, slave.ReadDoubleWordSet(Data));
            Assert.Equal(0x01000000u, Levels);
        }

        [Fact]
        public void AliasRead_OfClearTransmitAbort_Clears()
        {
            Setup(target: 0x23);
            Command(1 | Stop);
            Wait(4);
            Assert.Equal(1u, master.ReadDoubleWordXor(ClearAbort));
            Assert.Equal(0x07100710u, Flags);
        }

        // The slave holds SCL after its read request, ABORT waits for the byte. The full RX FIFO of the master does not hold the bus
        // before the address, and the byte is lost with RX_OVER
        [Fact]
        public void Abort_WithAFullReceiveFifo()
        {
            Setup(masterControl: MasterControl | 0x200);
            for(uint i = 1; i < 17; i++)
            {
                Command(Read | (i == 16 ? Stop : 0));
                Wait(2);
                slave.WriteDoubleWord(Data, i);
                Wait(2);
            }
            master.ReadDoubleWord(ClearAll);
            slave.ReadDoubleWord(ClearAll);
            Command(Read | Stop);
            Wait(3);
            AssertState(0x05300514, 0x0047003f, 0x00001000);
            master.WriteDoubleWord(Enable, 3);
            Wait(3);
            Assert.Equal(3u, master.ReadDoubleWord(Enable));
            AssertState(0x05300514, 0x0047003f, 0x00001000);
            Assert.Equal(0u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0u, slave.ReadDoubleWord(AbortSource));
            slave.WriteDoubleWord(Data, 0xc1);
            Wait(3);
            Assert.Equal(1u, master.ReadDoubleWord(Enable));
            AssertState(0x07b00752, 0x00060006, 0);
            Assert.Equal(0x00010000u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0x801u, master.ReadDoubleWord(Data));
            Wait(3);
            AssertState(0x07b00753, 0x00060006, 0);
            Assert.Equal(0u, slave.ReadDoubleWord(AbortSource));
        }

        [Fact]
        public void Abort_WaitsForTheSlaveThatHoldsScl()
        {
            Setup();
            Command(Read | Stop);
            Wait(3);
            master.WriteDoubleWord(Enable, 3);
            Wait(2);
            Assert.Equal(3u, master.ReadDoubleWord(Enable));
            AssertState(0x05300510, 0x00470027, 0);
            Assert.Equal(0u, master.ReadDoubleWord(AbortSource));
            slave.WriteDoubleWord(Data, 0xb1);
            Wait(3);
            Assert.Equal(1u, master.ReadDoubleWord(Enable));
            AssertState(0x07b00750, 0x00060006, 0);
            Assert.Equal(0x00010000u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0u, slave.ReadDoubleWord(AbortSource));
            Assert.Equal(0x8b1u, master.ReadDoubleWord(Data));
        }

        // The slave keeps SCL low: the bus stays busy, the disabled slave takes no data and ABORT of the master waits
        [Fact]
        public void Disable_OfTheSlaveDuringAReadRequest_HoldsTheBus()
        {
            Setup();
            Command(Read | Stop);
            Wait(3);
            slave.WriteDoubleWord(Enable, 0);
            Wait(3);
            Assert.Equal(1u, slave.ReadDoubleWord(EnableStatus));
            AssertState(0x05300510, 0x00470027, 0);
            slave.WriteDoubleWord(Data, 0xb2);
            Wait(3);
            Assert.Equal(1u, slave.ReadDoubleWord(EnableStatus));
            AssertState(0x05300510, 0x00470027, 0);
            master.WriteDoubleWord(Enable, 3);
            Wait(3);
            Assert.Equal(3u, master.ReadDoubleWord(Enable));
            Assert.Equal(1u, slave.ReadDoubleWord(EnableStatus));
            AssertState(0x05300510, 0x00470027, 0);
            Assert.Equal(0u, master.ReadDoubleWord(AbortSource));
            Assert.Equal(0u, master.ReadDoubleWord(Data));
        }

        private static void WriteAlias(RpI2cBase controller, int alias, uint offset, uint value)
        {
            switch(alias)
            {
            case XorAlias:
                controller.WriteDoubleWordXor(offset, value);
                break;
            case SetAlias:
                controller.WriteDoubleWordSet(offset, value);
                break;
            default:
                controller.WriteDoubleWordClear(offset, value);
                break;
            }
        }

        private void Setup(uint masterControl = MasterControl, uint slaveControl = SlaveControl, uint target = 0x17, uint own = 0x17)
        {
            Enabled(slave, slaveControl, 0x55, own);
            Enabled(master, masterControl, target, 0x55);
        }

        private static void Enabled(RpI2cBase controller, uint control, uint target, uint own)
        {
            controller.WriteDoubleWord(Control, control);
            controller.WriteDoubleWord(Target, target);
            controller.WriteDoubleWord(0x08, own);
            controller.WriteDoubleWord(0x14, 1500);
            controller.WriteDoubleWord(0x18, 1500);
            controller.WriteDoubleWord(0x1c, 1500);
            controller.WriteDoubleWord(0x20, 1500);
            controller.WriteDoubleWord(Enable, 1);
        }

        private void Command(uint value)
        {
            master.WriteDoubleWord(Data, value);
        }

        // Time of some bytes with a little more
        private void Wait(uint bytes)
        {
            Advance(bytes * 22 * 1500);
        }

        private void Advance(uint cycles)
        {
            ((BaseClockSource)machine.ClockSource).Advance(TimeInterval.FromNanoseconds(cycles * 8)); // MockClocks: 125 MHz
        }

        private uint ReadAll(RpI2cBase controller)
        {
            var last = 0u;
            for (var i = 0; i < 18; i++)
            {
                last = last << 8 | (controller.ReadDoubleWord(Data) & 0xff);
                Wait(2);
            }
            return last;
        }

        private void AssertState(uint flags, uint status, uint levels)
        {
            Assert.Equal($"{flags:x8} {status:x8} {levels:x8}", $"{Flags:x8} {Status:x8} {Levels:x8}");
        }

        private uint Flags => slave.ReadDoubleWord(RawInterrupts) << 16 | master.ReadDoubleWord(RawInterrupts);
        private uint Status => slave.ReadDoubleWord(StatusRegister) << 16 | master.ReadDoubleWord(StatusRegister);
        private uint Levels => slave.ReadDoubleWord(0x78) << 24 | slave.ReadDoubleWord(0x74) << 16 | master.ReadDoubleWord(0x78) << 8 | master.ReadDoubleWord(0x74);

        private readonly Machine machine;
        private readonly RpI2cBase master;
        private readonly RpI2cBase slave;

        private const int XorAlias = 0;
        private const int SetAlias = 1;
        private const int ClearAlias = 2;
        private const uint MasterControl = 0x63;
        private const uint SlaveControl = 0x22;
        private const uint Read = 0x100;
        private const uint Stop = 0x200;
        private const uint Restart = 0x400;
        private const uint Control = 0x00;
        private const uint Target = 0x04;
        private const uint Data = 0x10;
        private const uint RawInterrupts = 0x34;
        private const uint ClearAll = 0x40;
        private const uint ClearReadRequest = 0x50;
        private const uint ClearAbort = 0x54;
        private const uint Enable = 0x6c;
        private const uint StatusRegister = 0x70;
        private const uint AbortSource = 0x80;
        private const uint NackOnly = 0x84;
        private const uint AcknowledgeGeneralCall = 0x98;
        private const uint EnableStatus = 0x9c;
    }
}
