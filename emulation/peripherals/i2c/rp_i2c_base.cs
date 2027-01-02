/**
 * rp_i2c_base.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.I2C
{
    // I2C controller (DW_apb_i2c) of both chips, master and slave. Transfers take the time given by the SCL counters, with the
    // byte as the smallest step. The pins are not driven: devices are attached to the controller, and WiredTo connects two
    // controllers, also of one chip, as wires between their pins would do.
    // Flags, FIFOs, errors and DMA requests are measured on RP2350 (tests/hardware/i2c_questions), RP2040 is assumed to be the same.
    public abstract class RpI2cBase : SimpleContainer<II2CPeripheral>, IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral,
        IProvidesRegisterCollection<DoubleWordRegisterCollection>, IKnownSize, IBlockResettable, IDataRequestSource
    {
        protected RpI2cBase(IMachine machine, RpGpioBase gpio, int id, IRPClocks clocks, ulong address, uint componentVersion) : base(machine)
        {
            this.componentVersion = componentVersion;
            IRQ = new GPIO();
            DMATransmitRequest = new GPIO();
            DMAReceiveRequest = new GPIO();
            Connections = new Dictionary<int, IGPIO> { { TransmitRequestLine, DMATransmitRequest }, { ReceiveRequestLine, DMAReceiveRequest } };

            bus = new Bus();
            bus.Controllers.Add(this);
            RegistersCollection = new DoubleWordRegisterCollection(this);
            DefineRegisters();

            timer = new LimitTimer(machine.ClockSource, Math.Max(1, clocks.SystemClockFrequency), this, "SCL", limit: 1, direction: Direction.Ascending,
                enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true);
            timer.LimitReached += () => Execute(OnTimer);
            gpio.SubscribeOnFunctionChange((pin, function) =>
            {
                if(function == (id == 0 ? RpGpioFunction.I2C0_SDA : RpGpioFunction.I2C1_SDA) || function == (id == 0 ? RpGpioFunction.I2C0_SCL : RpGpioFunction.I2C1_SCL))
                {
                    gpio.DrivePin(pin, false, false, function); // released, the pull-up gives the level of an idle bus
                }
            });
            clocks.OnSystemClockChange(frequency => timer.Frequency = (ulong)Math.Max(1, frequency));

            var systemBus = machine.GetSystemBus(this);
            systemBus.Register(this, new BusMultiRegistration(address + 0x1000, 0x1000, "XOR"));
            systemBus.Register(this, new BusMultiRegistration(address + 0x2000, 0x1000, "SET"));
            systemBus.Register(this, new BusMultiRegistration(address + 0x3000, 0x1000, "CLEAR"));
            Reset();
        }

        public override void Reset()
        {
            Execute(ResetLocked);
        }

        // By RESETS, in the middle of a transfer. The devices are not reset: they have got the bytes written before
        public void ResetBlock()
        {
            Reset();
        }

        public uint ReadDoubleWord(long offset)
        {
            SyncTimeOfData(offset);
            var result = 0u;
            Execute(() => result = RegistersCollection.Read(offset));
            return result;
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            SyncTimeOfData(offset);
            Execute(() => RegistersCollection.Write(offset, value));
        }

        // An access to IC_DATA_CMD can start a byte: a command, or room in the RX FIFO for a held read. Its time is counted from
        // this instruction, not from the begin of the block
        private void SyncTimeOfData(long offset)
        {
            if(offset == (long)Registers.DataCommand && machine.SystemBus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU core && !core.IsHalted)
            {
                core.SyncTime();
            }
        }

        public ushort ReadWord(long offset)
        {
            return (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 2) * 8);
        }

        public byte ReadByte(long offset)
        {
            return (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        }

        // Narrow writes are copied to all byte lanes and write the whole register
        public void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        public void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        // An alias reads the register and writes the result back, with the side effects of the read: a byte is taken from the RX
        // FIFO of IC_DATA_CMD and sent as a command, IC_CLR_* clear their interrupts. Measured on RP2350 (i2c_questions, alias_*)
        [ConnectionRegion("XOR")]
        public void WriteDoubleWordXor(long offset, uint value)
        {
            SyncTimeOfData(offset);
            Execute(() => RegistersCollection.Write(offset, RegistersCollection.Read(offset) ^ value));
        }

        [ConnectionRegion("SET")]
        public void WriteDoubleWordSet(long offset, uint value)
        {
            SyncTimeOfData(offset);
            Execute(() => RegistersCollection.Write(offset, RegistersCollection.Read(offset) | value));
        }

        [ConnectionRegion("CLEAR")]
        public void WriteDoubleWordClear(long offset, uint value)
        {
            SyncTimeOfData(offset);
            Execute(() => RegistersCollection.Write(offset, RegistersCollection.Read(offset) & ~value));
        }

        [ConnectionRegion("XOR")]
        public uint ReadDoubleWordXor(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("SET")]
        public uint ReadDoubleWordSet(long offset)
        {
            return ReadDoubleWord(offset);
        }

        [ConnectionRegion("CLEAR")]
        public uint ReadDoubleWordClear(long offset)
        {
            return ReadDoubleWord(offset);
        }

        // The levels in IC_DMA_TDLR and IC_DMA_RDLR have no effect on the requests. A word written while TX_ABRT holds the FIFO
        // empty is lost, but it is requested
        public int GetRequestLevel(int line)
        {
            if(!active || !enabled)
            {
                return 0;
            }
            if(line == TransmitRequestLine)
            {
                return dmaTransmit ? FifoDepth - transmitFifo.Count : 0;
            }
            return dmaReceive ? receiveFifo.Count : 0;
        }

        public ulong GetRequestTotal(int line)
        {
            return line == TransmitRequestLine ? transmitTotal : receiveTotal;
        }

        // Connects SDA and SCL of two controllers of one machine, in a platform description: i2c1: { WiredTo: i2c0 }
        public RpI2cBase WiredTo
        {
            get => wiredTo;
            set
            {
                if(value == null || value.bus == bus)
                {
                    return;
                }
                if(value.machine != machine)
                {
                    throw new RecoverableException("Only I2C controllers of the same machine can be connected");
                }
                wiredTo = value;
                foreach(var controller in bus.Controllers.ToArray())
                {
                    value.bus.Controllers.Add(controller);
                    controller.bus = value.bus;
                }
            }
        }

        public long Size => 0x1000;

        public GPIO IRQ { get; }
        public GPIO DMATransmitRequest { get; }
        public GPIO DMAReceiveRequest { get; }
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }
        public DoubleWordRegisterCollection RegistersCollection { get; }

        // Both sides of a transfer change in one step, so there is one lock for all controllers of a bus. IRQ is set with the lock
        // held: set after it, a level computed by one thread could overwrite the newer one of another thread (timer, the other core).
        // DREQ is pulsed after the lock is released, because the DMA calls back into the FIFOs. A late pulse does no harm, the DMA
        // asks for the level itself
        private void Execute(Action action)
        {
            var current = bus;
            lock(current.Lock)
            {
                action();
                foreach(var controller in current.Controllers)
                {
                    controller.IRQ.Set((controller.RawInterrupts & controller.interruptMask) != 0);
                }
            }
            foreach(var controller in current.Controllers)
            {
                controller.NotifyRequests();
            }
        }

        private void NotifyRequests()
        {
            if(!requestsChanged)
            {
                return;
            }
            requestsChanged = false;
            if(GetRequestLevel(TransmitRequestLine) > 0)
            {
                DMATransmitRequest.Blink();
            }
            if(GetRequestLevel(ReceiveRequestLine) > 0)
            {
                DMAReceiveRequest.Blink();
            }
        }

        private void ResetLocked()
        {
            timer.Enabled = false;
            var wasMaster = bus.Master == this;
            if(wasMaster)
            {
                FinishDevice();
                bus.Master = null;
            }
            targets.Clear();
            state = State.Idle;
            slaveState = SlaveState.None;
            tenBitMatched = false;
            abortRequested = false;
            emptyReached = true;

            control = ResetControl;
            target = 0x55;
            ownAddress = 0x55;
            standardHigh = 0x28;
            standardLow = 0x2f;
            fastHigh = 0x06;
            fastLow = 0x0d;
            interruptMask = 0x8ff;
            receiveThreshold = 0;
            transmitThreshold = 0;
            enabled = false;
            active = false;
            sdaHold = 1;
            dataNackOnly = false;
            dmaTransmit = false;
            dmaReceive = false;
            dmaTransmitLevel = 0;
            dmaReceiveLevel = 0;
            sdaSetup = 0x64;
            acknowledgeGeneralCall = true;
            spikeLength = 7;
            latchedInterrupts = 0;
            abortSource = 0;
            transmitHeld = false;
            disabledWhileBusy = false;
            receivedDataLost = false;
            transmitFifo.Clear();
            receiveFifo.Reset();

            if(wasMaster)
            {
                bus.Released();
            }
            else
            {
                bus.Master?.Continue(); // it may wait for this slave
            }
        }

        // ---- Master ----

        private uint High => ((control & SpeedMask) == SpeedStandard ? standardHigh : fastHigh) + spikeLength + 7;
        private uint Low => ((control & SpeedMask) == SpeedStandard ? standardLow : fastLow) + 1;
        private uint Period => High + Low;

        private void Wait(uint cycles, State next)
        {
            state = next;
            timer.Enabled = false;
            timer.Limit = cycles;
            timer.Value = 0;
            timer.Enabled = true;
        }

        private void OnTimer()
        {
            switch(state)
            {
            case State.Start:
                Wait(9 * Period, State.Address);
                break;
            case State.Address:
                EndOfAddress();
                break;
            case State.SecondAddress:
                EndOfSecondAddress();
                break;
            case State.Write:
                targetsDone = 0;
                DeliverByte();
                break;
            case State.Read:
                EndOfReadData();
                break;
            case State.ReadAcknowledge:
                EndOfByte();
                break;
            case State.Restart:
                SendStart(true);
                break;
            case State.Stop:
                EndOfStop();
                break;
            case State.BusFree:
                state = State.Idle;
                bus.Released();
                break;
            }
        }

        // Something the master may wait for has happened
        private void Continue()
        {
            switch(state)
            {
            case State.Idle:
                StartIfPossible();
                break;
            case State.Hold:
                Next();
                break;
            case State.ReadHold:
                AcknowledgeRead();
                break;
            case State.ReadBlocked:
                BeginRead();
                break;
            case State.WriteWait:
                DeliverByte();
                break;
            }
        }

        private void StartIfPossible()
        {
            if(state != State.Idle || !active || !enabled || transmitFifo.Count == 0 || slaveState == SlaveState.Transmit)
            {
                return;
            }
            if((control & MasterMode) == 0)
            {
                Abort(AbortSource.MasterDisabled, transmitFifo.Count);
                return;
            }
            if(StartByte && (control & RestartEnable) == 0)
            {
                Abort(AbortSource.StartByteNoRestart, transmitFifo.Count);
                return;
            }
            if(bus.Master != null)
            {
                return;
            }
            bus.Master = this;
            startByteSent = false;
            tenBitSent = false;
            SendStart(false);
        }

        private void SendStart(bool repeated)
        {
            FinishDevice();
            targets.Clear();
            if(transmitFifo.Count != 0)
            {
                // It leaves the FIFO after the address
                command = transmitFifo.Peek();
            }
            foreach(var controller in bus.Controllers)
            {
                controller.SeeStart(repeated);
            }
            Wait(High, State.Start);
        }

        private bool StartByte => (target & (TargetSpecial | TargetStartByte)) == (TargetSpecial | TargetStartByte);
        private bool GeneralCall => (target & (TargetSpecial | TargetStartByte)) == TargetSpecial;
        private bool IsRead => (command & CommandRead) != 0;

        private void EndOfAddress()
        {
            if(StartByte && !startByteSent)
            {
                startByteSent = true;
                Wait(Period, State.Restart);
                return;
            }
            if(GeneralCall)
            {
                foreach(var controller in bus.Controllers)
                {
                    if(controller != this && controller.AcceptGeneralCall())
                    {
                        targets.Add(controller);
                    }
                }
                device = bus.FindDevice(0);
                // TX_FLUSH_CNT counts the present command here, unlike the NACK of a 7 or 10-bit address (i2c_questions, general_call_*)
                if(targets.Count == 0 && device == null)
                {
                    AbortAndStop(AbortSource.GeneralCallNoAcknowledge, transmitFifo.Count);
                }
                else if(IsRead)
                {
                    AbortAndStop(AbortSource.GeneralCallRead, transmitFifo.Count);
                }
                else
                {
                    BeginFirstByte();
                }
                return;
            }
            if((control & MasterTenBit) != 0)
            {
                var readAddress = tenBitSent && IsRead;
                FindTargets(controller => controller.AcceptTenBitFirst(target & 0x3ff, readAddress), FindTenBitDevice());
                if(targets.Count == 0 && device == null)
                {
                    AbortAndStop(AbortSource.TenBitFirstNoAcknowledge, transmitFifo.Count - 1);
                }
                else if(readAddress)
                {
                    BeginFirstByte();
                }
                else
                {
                    Wait(9 * Period, State.SecondAddress);
                }
                return;
            }
            FindTargets(controller => controller.AcceptSevenBit(target & 0x7f, IsRead), bus.FindDevice((int)target & 0x7f));
            if(targets.Count == 0 && device == null)
            {
                AbortAndStop(AbortSource.SevenBitNoAcknowledge, transmitFifo.Count - 1);
                return;
            }
            BeginFirstByte();
        }

        private void EndOfSecondAddress()
        {
            targets.RemoveAll(controller => !controller.AcceptTenBitSecond(target & 0x3ff));
            if(targets.Count == 0 && device == null)
            {
                AbortAndStop(AbortSource.TenBitSecondNoAcknowledge, transmitFifo.Count - 1);
                return;
            }
            tenBitSent = true;
            if(!IsRead)
            {
                BeginFirstByte();
            }
            else if((control & RestartEnable) == 0)
            {
                AbortAndStop(AbortSource.TenBitReadNoRestart, transmitFifo.Count - 1);
            }
            else
            {
                Wait(Period, State.Restart);
            }
        }

        private void FindTargets(Func<RpI2cBase, bool> accepts, II2CPeripheral foundDevice)
        {
            foreach(var controller in bus.Controllers)
            {
                if(controller != this && accepts(controller))
                {
                    targets.Add(controller);
                }
            }
            device = foundDevice;
        }

        // Devices with a 10-bit address are the ones registered above the 7-bit range. In the first byte only its upper bits are known,
        // a device with the same ones is not told apart from a missing one
        private II2CPeripheral FindTenBitDevice()
        {
            return (target & 0x3ff) > 0x7f ? bus.FindDevice((int)target & 0x3ff) : null;
        }

        private void BeginFirstByte()
        {
            firstByte = true;
            if(transmitFifo.Count == 0)
            {
                // Flushed while the address was sent
                Wait(Period, State.Stop);
                return;
            }
            if(abortRequested)
            {
                AbortAndStop(AbortSource.User, transmitFifo.Count - 1);
                return;
            }
            BeginByte();
        }

        private void BeginByte()
        {
            command = TakeTransmit();
            if(IsRead)
            {
                BeginRead();
            }
            else
            {
                Wait(9 * Period, State.Write);
            }
        }

        // With a full RX FIFO and RX_FIFO_FULL_HLD_CTRL the addressed slave still asks for data (RD_REQ) and may hold SCL itself.
        // ABORT ends the hold: the byte is received and lost with RX_OVER, then NACK and STOP (i2c_questions, abort_rx_full and
        // rx_full_answer). That ABORT also ends the hold when the data is already there (a device, or a slave with a word) is assumed
        private void BeginRead()
        {
            if(ReceiveBlocked)
            {
                if(targets.Count != 0)
                {
                    targets[0].RequestIfEmpty();
                }
                if(!abortRequested)
                {
                    state = State.ReadBlocked;
                    return;
                }
            }
            if(targets.Count != 0)
            {
                var data = targets[0].TransmitAsSlave();
                if(data == null)
                {
                    state = State.ReadBlocked;
                    return;
                }
                readData = data.Value;
            }
            else
            {
                FlushDevice();
                var data = device.Read(1);
                readData = data != null && data.Length > 0 ? data[0] : (byte)0xff;
            }
            Wait(8 * Period, State.Read);
        }

        private bool ReceiveBlocked => (control & HoldReceiveFull) != 0 && receiveFifo.Count == FifoDepth;

        private void EndOfReadData()
        {
            PushReceive(readData);
            AcknowledgeRead();
        }

        // SCL is held before the acknowledge until it is known whether another byte follows
        private void AcknowledgeRead()
        {
            var acknowledge = false;
            if(!abortRequested && (command & CommandStop) == 0)
            {
                if(transmitFifo.Count == 0)
                {
                    state = State.ReadHold;
                    return;
                }
                acknowledge = (transmitFifo.Peek() & (CommandRead | CommandRestart)) == CommandRead;
                if(acknowledge && ReceiveBlocked)
                {
                    state = State.ReadHold;
                    return;
                }
            }
            if(targets.Count != 0)
            {
                targets[0].SeeAcknowledge(acknowledge);
            }
            Wait(Period, State.ReadAcknowledge);
        }

        private void DeliverByte()
        {
            if(device != null)
            {
                if(targetsDone == 0 && state == State.Write)
                {
                    writeBuffer.Add((byte)command);
                }
            }
            while(targetsDone < targets.Count)
            {
                switch(targets[targetsDone].ReceiveAsSlave((byte)command))
                {
                case SlaveAnswer.Wait:
                    state = State.WriteWait;
                    return;
                case SlaveAnswer.NoAcknowledge:
                    targets.RemoveAt(targetsDone);
                    break;
                default:
                    targetsDone++;
                    break;
                }
            }
            if(targets.Count == 0 && device == null)
            {
                AbortAndStop(AbortSource.DataNoAcknowledge, transmitFifo.Count);
                return;
            }
            EndOfByte();
        }

        private void EndOfByte()
        {
            emptyReached |= transmitFifo.Count <= transmitThreshold;
            firstByte = false;
            if((command & CommandStop) != 0)
            {
                if(abortRequested)
                {
                    Abort(AbortSource.User, transmitFifo.Count);
                }
                Wait(Period, State.Stop);
                return;
            }
            Next();
        }

        private void Next()
        {
            if(abortRequested)
            {
                AbortAndStop(AbortSource.User, transmitFifo.Count);
                return;
            }
            if(transmitFifo.Count == 0)
            {
                state = State.Hold;
                return;
            }
            var next = transmitFifo.Peek();
            if((next & CommandRestart) == 0 && ((next ^ command) & CommandRead) == 0)
            {
                BeginByte();
            }
            else
            {
                // Without RESTART it is replaced by STOP and START
                Wait(Period, (control & RestartEnable) != 0 ? State.Restart : State.Stop);
            }
        }

        private void EndOfStop()
        {
            FinishDevice();
            targets.Clear();
            abortRequested = false;
            bus.Master = null;
            Wait(Low, State.BusFree);
            foreach(var controller in bus.Controllers)
            {
                controller.SeeStop(controller == this);
            }
        }

        private void AbortAndStop(AbortSource source, int flushed)
        {
            Abort(source, flushed);
            Wait(Period, State.Stop);
        }

        // The FIFO is held empty until TX_ABRT is cleared
        private void Abort(AbortSource source, int flushed)
        {
            abortSource = (abortSource & 0x1ffff) | (uint)source | (uint)Math.Max(0, flushed) << 23;
            latchedInterrupts |= Interrupts.TransmitAbort;
            transmitHeld = true;
            FlushTransmit();
            receiveFifo.Clear();
        }

        private void FlushDevice()
        {
            if(device != null && writeBuffer.Count != 0)
            {
                device.Write(writeBuffer.ToArray());
            }
            writeBuffer.Clear();
        }

        // At STOP and repeated START. A device gets all bytes written in between at once
        private void FinishDevice()
        {
            FlushDevice();
            device?.FinishTransmission();
            device = null;
        }

        // ---- Slave, called by the master on the same bus ----

        private bool SlaveEnabled => active && enabled && (control & SlaveDisable) == 0;

        private void SeeStart(bool repeated)
        {
            if(!active)
            {
                return;
            }
            latchedInterrupts |= Interrupts.Start | Interrupts.Activity;
            if(repeated && slaveState != SlaveState.None)
            {
                latchedInterrupts |= Interrupts.Restart;
            }
            if(!repeated)
            {
                tenBitMatched = false;
            }
            slaveState = SlaveState.None;
        }

        private void SeeStop(bool isMaster)
        {
            if(!active)
            {
                return;
            }
            if(isMaster || (control & StopIfAddressed) == 0 || (slaveState != SlaveState.None && !calledGenerally))
            {
                latchedInterrupts |= Interrupts.Stop;
            }
            slaveState = SlaveState.None;
            tenBitMatched = false;
            if(!enabled && (state == State.Idle || state == State.BusFree))
            {
                Deactivate();
            }
        }

        private bool AcceptSevenBit(uint address, bool read)
        {
            if(!SlaveEnabled || (control & SlaveTenBit) != 0 || (ownAddress & 0x7f) != address)
            {
                return false;
            }
            BeginSlave(read);
            return true;
        }

        private bool AcceptTenBitFirst(uint address, bool read)
        {
            if(!SlaveEnabled || (control & SlaveTenBit) == 0 || (ownAddress ^ address) >> 8 != 0 || (read && !tenBitMatched))
            {
                return false;
            }
            if(read)
            {
                BeginSlave(true);
            }
            return true;
        }

        private bool AcceptTenBitSecond(uint address)
        {
            if(ownAddress != address)
            {
                return false;
            }
            tenBitMatched = true;
            BeginSlave(false);
            return true;
        }

        private bool AcceptGeneralCall()
        {
            if(!SlaveEnabled || !acknowledgeGeneralCall)
            {
                return false;
            }
            BeginSlave(false);
            calledGenerally = true;
            latchedInterrupts |= Interrupts.GeneralCall;
            return true;
        }

        private void BeginSlave(bool read)
        {
            slaveState = read ? SlaveState.Transmit : SlaveState.Receive;
            firstByte = true;
            calledGenerally = false;
            requested = false;
            if(read && transmitFifo.Count != 0)
            {
                Abort(AbortSource.SlaveFlush, transmitFifo.Count);
            }
        }

        private SlaveAnswer ReceiveAsSlave(byte data)
        {
            if(!enabled && slaveState == SlaveState.Receive)
            {
                receivedDataLost = true;
            }
            if(!enabled || dataNackOnly || slaveState != SlaveState.Receive)
            {
                return SlaveAnswer.NoAcknowledge;
            }
            if(ReceiveBlocked)
            {
                return SlaveAnswer.Wait;
            }
            PushReceive(data);
            firstByte = false;
            return SlaveAnswer.Acknowledge;
        }

        // null: SCL is held until the program has written a word
        private byte? TransmitAsSlave()
        {
            if(slaveState != SlaveState.Transmit)
            {
                return 0xff; // it was reset, nobody drives SDA
            }
            if(transmitFifo.Count != 0 && (transmitFifo.Peek() & CommandRead) != 0)
            {
                Abort(AbortSource.SlaveReadCommand, transmitFifo.Count);
            }
            if(transmitFifo.Count == 0)
            {
                RequestIfEmpty();
                return null;
            }
            requested = false;
            return (byte)TakeTransmit();
        }

        // RD_REQ, once for each byte the master wants
        private void RequestIfEmpty()
        {
            if(slaveState == SlaveState.Transmit && transmitFifo.Count == 0 && !requested)
            {
                requested = true;
                latchedInterrupts |= Interrupts.ReadRequest;
            }
        }

        private void SeeAcknowledge(bool acknowledge)
        {
            if(acknowledge || slaveState != SlaveState.Transmit)
            {
                return;
            }
            slaveState = SlaveState.Done;
            latchedInterrupts |= Interrupts.ReceiveDone;
            if(transmitFifo.Count != 0)
            {
                Abort(AbortSource.SlaveFlush, transmitFifo.Count);
            }
        }

        // ---- FIFOs, enable ----

        private void WriteCommand(uint value)
        {
            if(!active || !enabled)
            {
                return;
            }
            if(transmitHeld)
            {
                transmitTotal++;
                requestsChanged = true;
                return;
            }
            if(transmitFifo.Count == FifoDepth)
            {
                latchedInterrupts |= Interrupts.TransmitOverflow;
                return;
            }
            transmitFifo.Enqueue(value);
            emptyReached &= transmitFifo.Count <= transmitThreshold;
            if(slaveState == SlaveState.Transmit)
            {
                bus.Master?.Continue();
            }
            else
            {
                Continue();
            }
        }

        private uint TakeTransmit()
        {
            transmitTotal++;
            requestsChanged = true;
            return transmitFifo.Dequeue();
        }

        private void FlushTransmit()
        {
            transmitTotal += (ulong)transmitFifo.Count;
            transmitFifo.Clear();
            emptyReached = true;
            requestsChanged = true;
        }

        private void PushReceive(byte data)
        {
            if(receiveFifo.Count == FifoDepth)
            {
                latchedInterrupts |= Interrupts.ReceiveOverflow;
                return;
            }
            receiveFifo.Push((ushort)(data | (firstByte ? FirstDataByte : 0u)));
            receiveTotal++;
            requestsChanged = true;
        }

        private uint ReadData()
        {
            if(receiveFifo.Count == 0)
            {
                if(active)
                {
                    latchedInterrupts |= Interrupts.ReceiveUnderflow;
                }
                return receiveFifo.Peek();
            }
            var result = receiveFifo.Pop();
            Continue();
            bus.Master?.Continue();
            return result;
        }

        private void WriteEnable(uint value)
        {
            var enable = (value & 1) != 0;
            if(enable && !enabled)
            {
                enabled = true;
                active = true;
                disabledWhileBusy = false;
                receivedDataLost = false;
                requestsChanged = true;
            }
            if((value & EnableAbort) != 0 && active)
            {
                if(state == State.Idle || state == State.BusFree)
                {
                    Abort(AbortSource.User, transmitFifo.Count);
                }
                else
                {
                    abortRequested = true;
                    Continue();
                }
            }
            if(!enable && enabled)
            {
                enabled = false;
                disabledWhileBusy = slaveState == SlaveState.Receive;
                if((state == State.Idle || state == State.BusFree) && slaveState == SlaveState.None)
                {
                    Deactivate();
                }
                else
                {
                    // The transfer goes on until the master sends STOP. Without the STOP bit in the present command it waits for an abort.
                    // A slave that has to answer a read keeps SCL low: it takes no data and the ABORT of the master waits, both stay
                    // busy (i2c_questions, disable_request_*). In the model a reset of the slave frees the bus
                    FlushTransmit();
                }
            }
        }

        private void Deactivate()
        {
            active = false;
            latchedInterrupts = 0;
            transmitHeld = false;
            FlushTransmit();
            receiveFifo.Clear();
        }

        private uint RawInterrupts
        {
            get
            {
                var result = latchedInterrupts;
                if(!active)
                {
                    return 0;
                }
                if(receiveFifo.Count > receiveThreshold)
                {
                    result |= Interrupts.ReceiveFull;
                }
                if(transmitFifo.Count <= transmitThreshold && ((control & TransmitEmptyControl) == 0 || emptyReached))
                {
                    result |= Interrupts.TransmitEmpty;
                }
                return result;
            }
        }

        private uint Status
        {
            get
            {
                var master = state != State.Idle && state != State.BusFree;
                var slave = slaveState != SlaveState.None;
                return (master || slave ? 1u : 0) | (transmitFifo.Count < FifoDepth ? 1u << 1 : 0) | (transmitFifo.Count == 0 ? 1u << 2 : 0)
                    | (receiveFifo.Count != 0 ? 1u << 3 : 0) | (receiveFifo.Count == FifoDepth ? 1u << 4 : 0) | (master ? 1u << 5 : 0) | (slave ? 1u << 6 : 0);
            }
        }

        private void ClearTransmitAbort()
        {
            latchedInterrupts &= ~Interrupts.TransmitAbort;
            transmitHeld = false;
            requestsChanged = true;
            // The number of flushed words stays. So does the reason while it is not removed
            abortSource &= 0xff800000 | (StartByte && (control & RestartEnable) == 0 ? (uint)AbortSource.StartByteNoRestart : 0);
        }

        private uint Clear(uint interrupts)
        {
            var result = (RawInterrupts & interrupts) != 0 ? 1u : 0;
            if((interrupts & Interrupts.TransmitAbort) != 0)
            {
                ClearTransmitAbort();
            }
            if((Status & 1) != 0)
            {
                interrupts &= ~Interrupts.Activity; // it stays while the controller is busy
            }
            latchedInterrupts &= ~interrupts;
            return result;
        }

        // ---- Registers ----

        private void DefineRegisters()
        {
            Define(Registers.Control, 10, () => control, value =>
            {
                // Bit 10 is read only, the speed can only be 1 or 2
                control = (value & 0x3ff & ~SpeedMask) | ((value & SpeedMask) == SpeedStandard ? SpeedStandard : SpeedFast);
            }, true);
            Define(Registers.TargetAddress, 12, () => target, value => target = value, true);
            Define(Registers.SlaveAddress, 10, () => ownAddress, value => ownAddress = value, true);
            Define(Registers.DataCommand, 12, ReadData, WriteCommand);
            Define(Registers.StandardHighCount, 16, () => standardHigh, value => standardHigh = Math.Max(6, value), true);
            Define(Registers.StandardLowCount, 16, () => standardLow, value => standardLow = Math.Max(8, value), true);
            Define(Registers.FastHighCount, 16, () => fastHigh, value => fastHigh = Math.Max(6, value), true);
            Define(Registers.FastLowCount, 16, () => fastLow, value => fastLow = Math.Max(8, value), true);
            Define(Registers.InterruptStatus, 13, () => RawInterrupts & interruptMask);
            Define(Registers.InterruptMask, 13, () => interruptMask, value => interruptMask = value);
            Define(Registers.RawInterruptStatus, 13, () => RawInterrupts);
            Define(Registers.ReceiveThreshold, 8, () => receiveThreshold, value => receiveThreshold = Math.Min(FifoDepth - 1, value));
            Define(Registers.TransmitThreshold, 8, () => transmitThreshold, value => transmitThreshold = Math.Min(FifoDepth - 1, value));
            Define(Registers.ClearInterrupts, 1, () => Clear(Interrupts.Latched));
            Define(Registers.ClearReceiveUnderflow, 1, () => Clear(Interrupts.ReceiveUnderflow));
            Define(Registers.ClearReceiveOverflow, 1, () => Clear(Interrupts.ReceiveOverflow));
            Define(Registers.ClearTransmitOverflow, 1, () => Clear(Interrupts.TransmitOverflow));
            Define(Registers.ClearReadRequest, 1, () => Clear(Interrupts.ReadRequest));
            Define(Registers.ClearTransmitAbort, 1, () => Clear(Interrupts.TransmitAbort));
            Define(Registers.ClearReceiveDone, 1, () => Clear(Interrupts.ReceiveDone));
            Define(Registers.ClearActivity, 1, () => Clear(Interrupts.Activity));
            Define(Registers.ClearStop, 1, () => Clear(Interrupts.Stop));
            Define(Registers.ClearStart, 1, () => Clear(Interrupts.Start));
            Define(Registers.ClearGeneralCall, 1, () => Clear(Interrupts.GeneralCall));
            Define(Registers.ClearRestart, 1, () => Clear(Interrupts.Restart));
            Define(Registers.Enable, 3, () => (enabled ? 1u : 0) | (abortRequested ? EnableAbort : 0), WriteEnable);
            Define(Registers.Status, 7, () => Status);
            Define(Registers.TransmitLevel, 5, () => (uint)transmitFifo.Count);
            Define(Registers.ReceiveLevel, 5, () => (uint)receiveFifo.Count);
            Define(Registers.SdaHold, 24, () => sdaHold, value => sdaHold = value, true);
            Define(Registers.AbortSource, 32, () => abortSource);
            Define(Registers.DataNackOnly, 1, () => dataNackOnly ? 1u : 0, value => dataNackOnly = value != 0);
            Define(Registers.DmaControl, 2, () => (dmaReceive ? 1u : 0) | (dmaTransmit ? 2u : 0), value =>
            {
                dmaReceive = (value & 1) != 0;
                dmaTransmit = (value & 2) != 0;
                requestsChanged = true;
            });
            // Writes of values that do not fit are ignored, only the lowest byte counts
            Define(Registers.DmaTransmitLevel, 8, () => dmaTransmitLevel, value => dmaTransmitLevel = value < FifoDepth ? value : dmaTransmitLevel);
            Define(Registers.DmaReceiveLevel, 8, () => dmaReceiveLevel, value => dmaReceiveLevel = value < FifoDepth ? value : dmaReceiveLevel);
            Define(Registers.SdaSetup, 8, () => sdaSetup, value => sdaSetup = value, true);
            Define(Registers.AcknowledgeGeneralCall, 1, () => acknowledgeGeneralCall ? 1u : 0, value => acknowledgeGeneralCall = value != 0);
            Define(Registers.EnableStatus, 3, () => (active ? 1u : 0) | (!enabled && disabledWhileBusy ? 2u : 0) | (!enabled && receivedDataLost ? 4u : 0));
            Define(Registers.SpikeLength, 8, () => spikeLength, value => spikeLength = Math.Max(1, value), true);
            Define(Registers.ComponentParameters, 32, () => 0);
            Define(Registers.ComponentVersion, 32, () => componentVersion);
            Define(Registers.ComponentType, 32, () => 0x44570140);
        }

        private void Define(Registers register, int width, Func<uint> read, Action<uint> write = null, bool onlyDisabled = false)
        {
            var definition = RegistersCollection.DefineRegister((long)register);
            if(write == null)
            {
                definition.WithValueField(0, width, FieldMode.Read, valueProviderCallback: _ => read(), name: register.ToString());
            }
            else
            {
                definition.WithValueField(0, width, valueProviderCallback: _ => read(), writeCallback: (_, value) =>
                {
                    if(onlyDisabled && enabled)
                    {
                        this.Log(LogLevel.Warning, "{0} can't be written while the controller is enabled", register);
                        return;
                    }
                    write((uint)value);
                }, name: register.ToString());
            }
            if(width < 32)
            {
                definition.WithReservedBits(width, 32 - width);
            }
        }

        private enum Registers : long
        {
            Control = 0x00,
            TargetAddress = 0x04,
            SlaveAddress = 0x08,
            DataCommand = 0x10,
            StandardHighCount = 0x14,
            StandardLowCount = 0x18,
            FastHighCount = 0x1c,
            FastLowCount = 0x20,
            InterruptStatus = 0x2c,
            InterruptMask = 0x30,
            RawInterruptStatus = 0x34,
            ReceiveThreshold = 0x38,
            TransmitThreshold = 0x3c,
            ClearInterrupts = 0x40,
            ClearReceiveUnderflow = 0x44,
            ClearReceiveOverflow = 0x48,
            ClearTransmitOverflow = 0x4c,
            ClearReadRequest = 0x50,
            ClearTransmitAbort = 0x54,
            ClearReceiveDone = 0x58,
            ClearActivity = 0x5c,
            ClearStop = 0x60,
            ClearStart = 0x64,
            ClearGeneralCall = 0x68,
            Enable = 0x6c,
            Status = 0x70,
            TransmitLevel = 0x74,
            ReceiveLevel = 0x78,
            SdaHold = 0x7c,
            AbortSource = 0x80,
            DataNackOnly = 0x84,
            DmaControl = 0x88,
            DmaTransmitLevel = 0x8c,
            DmaReceiveLevel = 0x90,
            SdaSetup = 0x94,
            AcknowledgeGeneralCall = 0x98,
            EnableStatus = 0x9c,
            SpikeLength = 0xa0,
            ClearRestart = 0xa8,
            ComponentParameters = 0xf4,
            ComponentVersion = 0xf8,
            ComponentType = 0xfc,
        }

        private static class Interrupts
        {
            public const uint ReceiveUnderflow = 1 << 0;
            public const uint ReceiveOverflow = 1 << 1;
            public const uint ReceiveFull = 1 << 2;
            public const uint TransmitOverflow = 1 << 3;
            public const uint TransmitEmpty = 1 << 4;
            public const uint ReadRequest = 1 << 5;
            public const uint TransmitAbort = 1 << 6;
            public const uint ReceiveDone = 1 << 7;
            public const uint Activity = 1 << 8;
            public const uint Stop = 1 << 9;
            public const uint Start = 1 << 10;
            public const uint GeneralCall = 1 << 11;
            public const uint Restart = 1 << 12;
            public const uint Latched = 0x1fff & ~(ReceiveFull | TransmitEmpty);
        }

        [Flags]
        private enum AbortSource : uint
        {
            SevenBitNoAcknowledge = 1 << 0,
            TenBitFirstNoAcknowledge = 1 << 1,
            TenBitSecondNoAcknowledge = 1 << 2,
            DataNoAcknowledge = 1 << 3,
            GeneralCallNoAcknowledge = 1 << 4,
            GeneralCallRead = 1 << 5,
            StartByteNoRestart = 1 << 9,
            TenBitReadNoRestart = 1 << 10,
            MasterDisabled = 1 << 11,
            SlaveFlush = 1 << 13,
            SlaveReadCommand = 1 << 15,
            User = 1 << 16,
        }

        private enum State
        {
            Idle,
            Start,
            Address,
            SecondAddress,
            Write,
            WriteWait, // a slave holds SCL, its RX FIFO is full
            Read,
            ReadBlocked, // a slave has no data yet, or there is no room for the byte
            ReadHold, // the next command is not known yet
            ReadAcknowledge,
            Hold, // no command, no STOP
            Restart,
            Stop,
            BusFree,
        }

        private enum SlaveState
        {
            None,
            Receive,
            Transmit,
            Done, // the master took the last byte
        }

        private enum SlaveAnswer
        {
            Acknowledge,
            NoAcknowledge,
            Wait,
        }

        // The wires: all controllers connected to each other
        private class Bus
        {
            public II2CPeripheral FindDevice(int address)
            {
                foreach(var controller in Controllers)
                {
                    foreach(var child in controller.ChildCollection)
                    {
                        if(child.Key == address)
                        {
                            return child.Value;
                        }
                    }
                }
                return null;
            }

            public void Released()
            {
                foreach(var controller in Controllers)
                {
                    controller.StartIfPossible();
                }
            }

            public readonly object Lock = new object();
            public readonly List<RpI2cBase> Controllers = new List<RpI2cBase>();
            public RpI2cBase Master;
        }

        // The entry after the last one is read from an empty FIFO
        private class ReceiveFifo
        {
            public void Push(ushort value)
            {
                entries[(first + Count) % FifoDepth] = value;
                Count++;
            }

            public ushort Pop()
            {
                var result = entries[first];
                first = (first + 1) % FifoDepth;
                Count--;
                return result;
            }

            public ushort Peek()
            {
                return entries[first];
            }

            public void Clear()
            {
                first = 0;
                Count = 0;
            }

            public void Reset()
            {
                Clear();
                Array.Clear(entries, 0, entries.Length);
            }

            public int Count { get; private set; }

            private readonly ushort[] entries = new ushort[FifoDepth];
            private int first;
        }

        private Bus bus;
        private RpI2cBase wiredTo;
        private State state;
        private uint command;
        private byte readData;
        private bool startByteSent;
        private bool tenBitSent;
        private bool emptyReached; // for TX_EMPTY_CTRL: a byte has ended since the FIFO got down to the threshold
        private bool abortRequested;
        private int targetsDone;
        private II2CPeripheral device;

        private SlaveState slaveState;
        private bool firstByte;
        private bool calledGenerally;
        private bool tenBitMatched;
        private bool requested;

        private uint control;
        private uint target;
        private uint ownAddress;
        private uint standardHigh;
        private uint standardLow;
        private uint fastHigh;
        private uint fastLow;
        private uint interruptMask;
        private uint receiveThreshold;
        private uint transmitThreshold;
        private uint sdaHold;
        private uint sdaSetup;
        private uint spikeLength;
        private uint abortSource;
        private uint latchedInterrupts;
        private uint dmaTransmitLevel;
        private uint dmaReceiveLevel;
        private bool dmaTransmit;
        private bool dmaReceive;
        private bool dataNackOnly;
        private bool acknowledgeGeneralCall;
        private bool disabledWhileBusy;
        private bool receivedDataLost;
        private bool enabled; // IC_ENABLE
        private bool active; // IC_ENABLE_STATUS, goes on after IC_ENABLE is cleared until the transfer has ended
        private bool transmitHeld;
        private volatile bool requestsChanged;
        private ulong transmitTotal;
        private ulong receiveTotal;

        private readonly uint componentVersion;
        private readonly LimitTimer timer;
        private readonly Queue<uint> transmitFifo = new Queue<uint>();
        private readonly ReceiveFifo receiveFifo = new ReceiveFifo();
        private readonly List<byte> writeBuffer = new List<byte>();
        private readonly List<RpI2cBase> targets = new List<RpI2cBase>();

        private const int FifoDepth = 16;
        private const int TransmitRequestLine = 0;
        private const int ReceiveRequestLine = 1;
        private const uint ResetControl = 0x65;
        private const uint MasterMode = 1 << 0;
        private const uint SpeedMask = 3 << 1;
        private const uint SpeedStandard = 1 << 1;
        private const uint SpeedFast = 2 << 1;
        private const uint SlaveTenBit = 1 << 3;
        private const uint MasterTenBit = 1 << 4;
        private const uint RestartEnable = 1 << 5;
        private const uint SlaveDisable = 1 << 6;
        private const uint StopIfAddressed = 1 << 7;
        private const uint TransmitEmptyControl = 1 << 8;
        private const uint HoldReceiveFull = 1 << 9;
        private const uint TargetStartByte = 1 << 10;
        private const uint TargetSpecial = 1 << 11;
        private const uint CommandRead = 1 << 8;
        private const uint CommandStop = 1 << 9;
        private const uint CommandRestart = 1 << 10;
        private const uint FirstDataByte = 1 << 11;
        private const uint EnableAbort = 1 << 1;
    }
}
