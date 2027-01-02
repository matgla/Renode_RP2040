/**
 * rp_uart_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Extensions;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.UART
{
    // PL011 of both chips, RP2040 4.2 and RP2350 12.1: the register
    // descriptions are the same, so the model is shared. Behaviour follows
    // measurements on RP2350, tests/hardware/uart_questions, RP2040 is
    // assumed to be the same.
    //
    // Time is lazy: every register access, DMA query and pin event advances
    // the transmitter and the line queue to the current virtual time.
    // A character takes 1 + WLEN + parity + stop bits, one bit is
    // (64 * IBRD + FBRD) / (4 * clk_peri) long. IBRD works after a write
    // of LCR_H, FBRD at once. Characters from WriteChar wait in a line
    // queue and arrive one per character time; the first on an idle line
    // arrives at once. RX and TX FIFOs have 32 places, 1 without FEN.
    // Interrupts follow transitions of the level at the trigger, ICR
    // clears them only. DMA requests are the stored characters and the
    // free places, without the enable bit or UARTEN, TX also without TXE.
    //
    // Pins: TX is driven high on an idle line and RTS follows CR.RTS.
    // RX is not decoded from the pins yet, and TX does not emit bit
    // edges, so two UARTs wired by pins do not talk to each other.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord | AllowedTranslation.DoubleWordToByte)]
    public abstract class RpUartBase : UARTBase, IRP2040Peripheral, IBytePeripheral, IWordPeripheral, IProvidesRegisterCollection<DoubleWordRegisterCollection>, IDataRequestSource
    {
        protected RpUartBase(IMachine machine, ulong address, RpGpioBase gpio, int id, IRPClocks clocks)
            : base(machine)
        {
            this.machine = machine;
            this.gpio = gpio;
            this.id = id;
            this.clocks = clocks;
            IRQ = new GPIO();
            DMAReceiveRequest = new GPIO();
            DMATransmitRequest = new GPIO();
            interruptRawStatuses = new bool[InterruptsCount];
            interruptMasks = new bool[InterruptsCount];
            txFifo = new Queue<byte>();
            rxFifo = new Queue<uint>();
            rxPending = new Queue<RxPending>();
            peripheralID = new uint[4] { 0x11, 0x10, 0x34, 0x0 };
            primeCellID = new uint[4] { 0x0D, 0xF0, 0x05, 0xB1 };
            RegistersCollection = new DoubleWordRegisterCollection(this);
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
            eventTimer = new LimitTimer(machine.ClockSource, 1000000000UL, this, "UART",
                direction: Direction.Ascending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true);
            eventTimer.LimitReached += OnEventTimer;
            if (gpio != null)
            {
                gpio.SubscribeOnFunctionChange(OnFunctionChange);
            }
            DefineRegisters();
            Reset();
        }

        private ulong Now()
        {
            return machine.ClockSource.CurrentValue.TotalNanoseconds;
        }

        private ulong ClkPeri()
        {
            return clocks?.PeripheralClockFrequency ?? 0;
        }

        private ulong Divisor()
        {
            return 64 * integerBaudRate + fractionalBaudRate;
        }

        private bool LineValid()
        {
            return Divisor() != 0 && ClkPeri() != 0;
        }

        // Nanoseconds of one character at the divisors of now
        private ulong CharacterDurationNs()
        {
            if (!LineValid())
            {
                return ulong.MaxValue;
            }
            var bits = 1 + 5 + (int)wordLength.Value + (parityEnable.Value ? 1 : 0) + (twoStopBitsSelect.Value ? 2 : 1);
            return (ulong)Math.Round(bits * (double)Divisor() * 1e9 / (4.0 * ClkPeri()));
        }

        private int FifoCapacity()
        {
            return enableFifoBuffers.Value ? 32 : 1;
        }

        private int RxTrigger()
        {
            if (!enableFifoBuffers.Value)
            {
                return 1;
            }
            switch ((int)receiveInterruptFifoLevelSelect.Value)
            {
                case 0: return 4;
                case 1: return 8;
                case 2: return 16;
                case 3: return 24;
                case 4: return 28;
                default: return int.MaxValue; // reserved levels never interrupt
            }
        }

        private int TxTrigger()
        {
            if (!enableFifoBuffers.Value)
            {
                return 1;
            }
            switch ((int)transmitInterruptFifoLevelSelect.Value)
            {
                case 0: return 4;
                case 1: return 8;
                case 2: return 16;
                case 3: return 24;
                case 4: return 28;
                default: return int.MaxValue;
            }
        }

        private int WordMask()
        {
            return (1 << ((int)wordLength.Value + 5)) - 1;
        }

        // Advances the shift register and the line queue to now. Completed
        // characters are collected and delivered after the lock is released.
        private void AdvanceLocked(ulong now)
        {
            if (shiftActive && txEndNs != ulong.MaxValue && now >= txEndNs)
            {
                shiftActive = false;
                if (loopbackEnable.Value)
                {
                    DeliverRxLocked(shiftChar, 0, now);
                }
                else
                {
                    TransmitCharacter(shiftChar);
                }
                StartTxLocked(now);
            }
            else if (shiftActive && txEndNs == ulong.MaxValue && LineValid())
            {
                txEndNs = now + CharacterDurationNs();
            }
            AdvanceRxLocked(now);
            UpdateInterruptsLocked(now);
        }

        private void StartTxLocked(ulong now)
        {
            if (shiftActive || txFifo.Count == 0 || !uartEnable.Value || !transmitEnable.Value || CtsBlocks())
            {
                return;
            }
            shiftChar = txFifo.Dequeue();
            txBlinkPending = true;
            shiftActive = true;
            txEndNs = LineValid() ? now + CharacterDurationNs() : ulong.MaxValue;
            UpdateInterruptsLocked(now);
        }

        // CTS high blocks a character while CTSEN is set. Without a CTS
        // pin the line is high.
        private bool CtsBlocks()
        {
            if (!ctsEnable.Value)
            {
                return false;
            }
            if (gpio == null)
            {
                return true;
            }
            return (gpio.GetGpioStateBitmap() & gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_CTS))) != 0;
        }

        private void AdvanceRxLocked(ulong now)
        {
            while (rxPending.Count > 0 && rxPending.Peek().ArrivalNs <= now)
            {
                var pending = rxPending.Dequeue();
                DeliverRxLocked(pending.Character, pending.ErrorFlags, now);
            }
        }

        private void DeliverRxLocked(byte character, uint errorFlags, ulong now)
        {
            if (!uartEnable.Value || !receiveEnable.Value)
            {
                return;
            }
            if (rxFifo.Count >= FifoCapacity())
            {
                // Overrun: the new character is lost, OE is set at once in
                // RIS and RSR, and in DR of the next stored character only.
                interruptRawStatuses[(int)Interrupts.OverrunError] = true;
                overrunSticky = true;
                overrunNext = true;
                UpdateInterruptsLocked(now);
                return;
            }
            uint entry = (uint)(character & WordMask()) | errorFlags;
            if (overrunNext)
            {
                entry |= 1u << 11;
                overrunNext = false;
            }
            rxFifo.Enqueue(entry);
            rxBlinkPending = true;
            ++receivedCharacters;
            if ((errorFlags & 0x1u) != 0)
            {
                interruptRawStatuses[(int)Interrupts.FramingError] = true;
            }
            if ((errorFlags & 0x2u) != 0)
            {
                interruptRawStatuses[(int)Interrupts.ParityError] = true;
            }
            if ((errorFlags & 0x4u) != 0)
            {
                interruptRawStatuses[(int)Interrupts.BreakError] = true;
            }
            lastRxEndNs = now;
            interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = false;
            UpdateInterruptsLocked(now);
        }

        private void UpdateInterruptsLocked(ulong now)
        {
            var rxLevel = rxFifo.Count;
            var rxTrigger = RxTrigger();
            if (rxLevel >= rxTrigger && prevRxLevel < rxTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Receive] = true;
            }
            else if (rxLevel < rxTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Receive] = false;
            }
            prevRxLevel = rxLevel;

            var txLevel = txFifo.Count;
            var txTrigger = TxTrigger();
            if (txLevel <= txTrigger && prevTxLevel > txTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Transmit] = true;
            }
            else if (txLevel > txTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Transmit] = false;
            }
            prevTxLevel = txLevel;

            if (interruptMasks[(int)Interrupts.ReceiveTimeout] && uartEnable.Value && rxLevel > 0
                && LineValid() && now >= lastRxEndNs + 32 * BitDurationNs())
            {
                interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = true;
            }
            else if (rxLevel == 0)
            {
                interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = false;
            }
            IRQ.Set(MaskedInterruptStatus != 0);
        }

        private ulong BitDurationNs()
        {
            return LineValid() ? (ulong)Math.Round((double)Divisor() * 1e9 / (4.0 * ClkPeri())) : ulong.MaxValue;
        }

        // Runs an operation under the lock, advancing the line first
        private T WithAdvance<T>(Func<T> operation)
        {
            T result;
            lock (innerLock)
            {
                AdvanceLocked(Now());
                result = operation();
                UpdateInterruptsLocked(Now());
                RescheduleLocked();
            }
            AfterLock();
            return result;
        }

        // The DMA wakes on a rising edge of the request lines, so a
        // character that arrived and a free place have to blink them
        private void AfterLock()
        {
            if (rxBlinkPending)
            {
                rxBlinkPending = false;
                DMAReceiveRequest.Blink();
            }
            if (txBlinkPending)
            {
                txBlinkPending = false;
                DMATransmitRequest.Blink();
            }
        }

        // Arms the timer for the next character end or line arrival
        private void RescheduleLocked()
        {
            ulong? next = null;
            if (shiftActive && txEndNs != ulong.MaxValue)
            {
                next = txEndNs;
            }
            if (rxPending.Count > 0 && (next == null || rxPending.Peek().ArrivalNs < next.Value))
            {
                next = rxPending.Peek().ArrivalNs;
            }
            var now = Now();
            if (!next.HasValue || next.Value <= now)
            {
                eventTimer.Enabled = false;
                return;
            }
            eventTimer.Limit = Math.Max(1UL, next.Value - now);
            eventTimer.Value = 0;
            eventTimer.Enabled = true;
        }

        private void OnEventTimer()
        {
            lock (innerLock)
            {
                AdvanceLocked(Now());
                UpdateInterruptsLocked(Now());
                RescheduleLocked();
            }
            AfterLock();
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) ^ value);
                return 0;
            });
        }

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) | value);
                return 0;
            });
        }

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) & ~value);
                return 0;
            });
        }

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset));
        }

        [ConnectionRegion("SET")]
        public virtual uint ReadDoubleWordSet(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset));
        }

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset));
        }

        public long Size => 0x1000;

        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        public int GetRequestLevel(int line)
        {
            int level;
            lock (innerLock)
            {
                AdvanceLocked(Now());
                if (line == ReceiveRequestLine)
                {
                    level = dmaRxEnable.Value && uartEnable.Value && !(dmaOnErr.Value && ErrorInterruptSet()) ? rxFifo.Count : 0;
                }
                else
                {
                    level = txdmae.Value && uartEnable.Value && transmitEnable.Value ? FifoCapacity() - txFifo.Count - (shiftActive ? 1 : 0) : 0;
                    if (level < 0)
                    {
                        level = 0;
                    }
                }
                UpdateInterruptsLocked(Now());
                RescheduleLocked();
            }
            AfterLock();
            return level;
        }

        private bool ErrorInterruptSet()
        {
            return interruptRawStatuses[(int)Interrupts.FramingError] || interruptRawStatuses[(int)Interrupts.ParityError]
                || interruptRawStatuses[(int)Interrupts.BreakError] || interruptRawStatuses[(int)Interrupts.OverrunError];
        }

        public ulong GetRequestTotal(int line)
        {
            return line == ReceiveRequestLine ? receivedCharacters : transmitRequests;
        }

        public byte ReadByte(long offset)
        {
            return this.ReadByteUsingDoubleWord(offset);
        }

        public ushort ReadWord(long offset)
        {
            return this.ReadWordUsingDoubleWord(offset);
        }

        public void WriteByte(long offset, byte value)
        {
            WriteNarrow(offset, value * 0x01010101u);
        }

        public void WriteWord(long offset, ushort value)
        {
            WriteNarrow(offset, value * 0x00010001u);
        }

        private void WriteNarrow(long offset, uint value)
        {
            var register = offset & ~3L;
            WriteDoubleWord(register, register == (long)Registers.Data ? (byte)value : value);
        }

        public uint ReadDoubleWord(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset));
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, value);
                return 0;
            });
        }

        public override void Reset()
        {
            base.Reset();
            lock (innerLock)
            {
                RegistersCollection.Reset();
                IRQ.Unset();
                DMAReceiveRequest.Unset();
                DMATransmitRequest.Unset();
                for (int i = 0; i < InterruptsCount; ++i)
                {
                    interruptRawStatuses[i] = false;
                    interruptMasks[i] = false;
                }
                fractionalBaudRate = 0;
                integerBaudRate = 0;
                pendingIntegerBaudRate = 0;
                txFifo.Clear();
                rxFifo.Clear();
                rxPending.Clear();
                shiftActive = false;
                shiftChar = 0;
                txEndNs = 0;
                lineFreeNs = 0;
                lastRxArrivalNs = 0;
                lastRxEndNs = 0;
                prevRxLevel = 0;
                prevTxLevel = 0;
                rsrErrorFlags = 0;
                overrunSticky = false;
                overrunNext = false;
                receivedCharacters = 0;
                transmitRequests = 0;
                eventTimer.Enabled = false;
                UpdateInterruptsLocked(Now());
            }
        }

        public override uint BaudRate
        {
            get
            {
                var divisor = Divisor();
                if (divisor == 0 || ClkPeri() == 0)
                {
                    return 0;
                }
                return (uint)(4 * ClkPeri() / divisor);
            }
        }

        public GPIO IRQ { get; }
        public GPIO DMAReceiveRequest { get; }
        public GPIO DMATransmitRequest { get; }
        public IReadOnlyDictionary<int, IGPIO> Connections => new Dictionary<int, IGPIO> { { TransmitRequestLine, DMATransmitRequest }, { ReceiveRequestLine, DMAReceiveRequest } };

        public override Parity ParityBit
        {
            get
            {
                if (!parityEnable.Value)
                {
                    return Parity.None;
                }
                if (!evenParitySelect.Value)
                {
                    return stickParitySelect.Value ? Parity.Forced1 : Parity.Odd;
                }
                return stickParitySelect.Value ? Parity.Forced0 : Parity.Even;
            }
        }

        public DoubleWordRegisterCollection RegistersCollection { get; }

        public override Bits StopBits => twoStopBitsSelect.Value ? Bits.Two : Bits.One;

        protected override void CharWritten()
        {
            // The RX FIFO is handled by WriteChar, this is only reached
            // from the base queue, which stays empty.
            lock (innerLock)
            {
                UpdateInterruptsLocked(Now());
            }
        }

        protected override void QueueEmptied()
        {
            lock (innerLock)
            {
                UpdateInterruptsLocked(Now());
            }
        }

        protected override bool IsReceiveEnabled
        {
            get
            {
                return uartEnable.Value && receiveEnable.Value;
            }
        }

        public override void WriteChar(byte value)
        {
            EnqueueLine(value, 0);
        }

        private void EnqueueLine(byte character, uint errorFlags)
        {
            lock (innerLock)
            {
                AdvanceLocked(Now());
                var now = Now();
                var arrival = now;
                if (rxPending.Count > 0)
                {
                    arrival = Math.Max(now, lastRxArrivalNs + CharacterDurationNs());
                }
                else if (now < lineFreeNs)
                {
                    arrival = lineFreeNs;
                }
                lastRxArrivalNs = arrival;
                rxPending.Enqueue(new RxPending(character, errorFlags, arrival));
                lineFreeNs = arrival + CharacterDurationNs();
                AdvanceRxLocked(now);
                UpdateInterruptsLocked(now);
                RescheduleLocked();
            }
            AfterLock();
        }

        // A frame from outside with framing and parity errors, without pins.
        // The bits of the flags follow DR and RSR: FE = 1, PE = 2.
        public void WriteFrame(byte character, bool framingError, bool parityError)
        {
            var flags = (framingError ? 1u : 0u) | (parityError ? 2u : 0u);
            EnqueueLine(character, flags);
        }

        // A break on the line: one character 0x500, 0x700 with odd parity.
        public void SendBreakToReceiver()
        {
            var flags = 1u | 4u;
            if (parityEnable.Value && !evenParitySelect.Value)
            {
                flags |= 2u;
            }
            EnqueueLine(0, flags);
        }

        private void ClearInterrupt(int interrupt)
        {
            interruptRawStatuses[interrupt] = false;
            if (interrupt == (int)Interrupts.ReceiveTimeout)
            {
                lastRxEndNs = Now();
            }
            UpdateInterruptsLocked(Now());
        }

        private RpGpioFunction Func(RpGpioFunction baseFunction)
        {
            return (RpGpioFunction)((int)baseFunction + 4 * id);
        }

        private void OnFunctionChange(int pin, RpGpioFunction function)
        {
            if (gpio == null)
            {
                return;
            }
            if (function == Func(RpGpioFunction.UART0_TX))
            {
                gpio.DrivePin(pin, true, true, function);
            }
            else if (function == Func(RpGpioFunction.UART0_RTS))
            {
                gpio.DrivePin(pin, !rtsFlag.Value, true, function);
            }
        }

        private void DriveRtsPins()
        {
            if (gpio == null)
            {
                return;
            }
            var mask = gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_RTS));
            for (; mask != 0; mask &= mask - 1)
            {
                int pin = System.Numerics.BitOperations.TrailingZeroCount(mask);
                if (pin < gpio.NumberOfPins)
                {
                    gpio.DrivePin(pin, !rtsFlag.Value, true, Func(RpGpioFunction.UART0_RTS));
                }
            }
        }

        private void DefineRegisters()
        {
            Registers.Data.Define(this)
                .WithValueField(0, 8, name: "DATA - Receive (read) / Transmit (write) data character",
                    valueProviderCallback: _ => ReadDataRegister(),
                    writeCallback: (_, newValue) => WriteDataRegister((uint)newValue))
                .WithFlag(8, FieldMode.Read, name: "FE - Framing error", valueProviderCallback: _ => (lastReadErrorFlags & 1u) != 0)
                .WithFlag(9, FieldMode.Read, name: "PE - Parity error", valueProviderCallback: _ => (lastReadErrorFlags & 2u) != 0)
                .WithFlag(10, FieldMode.Read, name: "BE - Break error", valueProviderCallback: _ => (lastReadErrorFlags & 4u) != 0)
                .WithFlag(11, FieldMode.Read, name: "OE - Overrun error", valueProviderCallback: _ => (lastReadErrorFlags & 8u) != 0)
                .WithReservedBits(12, 4)
                ;

            Registers.Control.Define(this, 0x300)
                .WithFlag(0, out uartEnable, name: "UARTEN - UART enable",
                    changeCallback: (_, value) => { if (value) { txBlinkPending = true; StartTxLocked(Now()); } })
                .WithTaggedFlag("SIREN - SIR enable", 1)
                .WithTaggedFlag("SIRLP - IrDA SIR low power mode", 2)
                .WithFlags(3, 4, name: "Vendor specific")
                .WithFlag(7, out loopbackEnable, name: "LBE - Loop back enable")
                .WithFlag(8, out transmitEnable, name: "TXE - Transmit enable",
                    changeCallback: (_, value) => { if (value) { txBlinkPending = true; StartTxLocked(Now()); } })
                .WithFlag(9, out receiveEnable, name: "RXE - Receive enable")
                .WithFlag(10, name: "DTR - Data transmit ready")
                .WithFlag(11, out rtsFlag, name: "RTS - Request to send",
                    changeCallback: (_, __) => DriveRtsPins())
                .WithTaggedFlag("Out1", 12)
                .WithTaggedFlag("Out2", 13)
                .WithFlag(14, out rtsEnable, name: "RTSEn - RTS hardware flow control enable")
                .WithFlag(15, out ctsEnable, name: "CTSEn - CTS hardware flow control enable")
                ;

            Registers.Flag.Define(this)
                .WithFlag(0, FieldMode.Read, name: "CTS - Clear to send", valueProviderCallback: _ => true)
                .WithFlag(1, FieldMode.Read, name: "DSR - Data set ready", valueProviderCallback: _ => true)
                .WithFlag(2, FieldMode.Read, name: "DCD - Data carrier detect", valueProviderCallback: _ => true)
                .WithFlag(3, FieldMode.Read, name: "BUSY - UART busy", valueProviderCallback: _ => shiftActive || txFifo.Count > 0)
                .WithFlag(4, FieldMode.Read, name: "RXFE - Receive FIFO empty", valueProviderCallback: _ => rxFifo.Count == 0)
                .WithFlag(5, FieldMode.Read, name: "TXFF - Transmit FIFO full", valueProviderCallback: _ => txFifo.Count >= FifoCapacity())
                .WithFlag(6, FieldMode.Read, name: "RXFF - Receive FIFO full", valueProviderCallback: _ => rxFifo.Count >= FifoCapacity())
                .WithFlag(7, FieldMode.Read, name: "TXFE - Transmit FIFO empty", valueProviderCallback: _ => txFifo.Count == 0)
                .WithFlag(8, FieldMode.Read, name: "RI - Ring indicator", valueProviderCallback: _ => true)
                .WithReservedBits(9, 7)
                ;

            Registers.RawInterruptStatus.Define(this)
                .WithFlags(0, 11, FieldMode.Read, valueProviderCallback: (interrupt, _) => interruptRawStatuses[interrupt])
                .WithReservedBits(11, 5)
                ;

            Registers.LineControl.Define(this)
                .WithFlag(0, out breakFlag, name: "BRK - Send break",
                    changeCallback: (_, value) => { if (value) { StartBreakLocked(); } })
                .WithFlag(1, out parityEnable, name: "PEN - Parity enable")
                .WithFlag(2, out evenParitySelect, name: "EPS - Even parity select")
                .WithFlag(3, out twoStopBitsSelect, name: "STP2 - Two stop bits select")
                .WithFlag(4, out enableFifoBuffers, name: "FEN - Enable FIFOs",
                    writeCallback: (oldValue, newValue) => OnLineControlWritten(oldValue, newValue))
                .WithEnumField(5, 2, out wordLength, name: "WLEN - Word length")
                .WithFlag(7, out stickParitySelect, name: "SPS - Stick parity select")
                .WithReservedBits(8, 8)
                ;

            Registers.IrDALowPowerCounter.Define(this)
                .WithTag("ILPDVSR - 8-bit low-power divisor value.", 0, 8)
                .WithReservedBits(8, 24)
                ;

            Registers.InterruptMask.Define(this)
                .WithFlags(0, 11, changeCallback: (interrupt, oldValue, newValue) =>
                {
                    interruptMasks[interrupt] = newValue;
                    // Writing RTIM restarts the timeout count, [HW Q6]
                    if (interrupt == (int)Interrupts.ReceiveTimeout && newValue && !oldValue)
                    {
                        lastRxEndNs = Now();
                    }
                    UpdateInterruptsLocked(Now());
                })
                .WithReservedBits(11, 5)
                ;

            Registers.IntegerBaudRate.Define(this)
                .WithValueField(0, 16, valueProviderCallback: _ => pendingIntegerBaudRate,
                    writeCallback: (_, value) => { pendingIntegerBaudRate = value; }, name: "BAUD DIVINT - The integer baud rate divisor.")
                ;

            Registers.FractionalBaudRate.Define(this)
                .WithValueField(0, 6, valueProviderCallback: _ => fractionalBaudRate,
                    writeCallback: (_, value) => { fractionalBaudRate = value; }, name: "BAUD DIVFRAC - The fractional baud rate divisor")
                .WithReservedBits(6, 10)
                ;

            Registers.DMAControl.Define(this)
                .WithFlag(0, out dmaRxEnable, name: "RXDMAE - Receive DMA enable",
                    changeCallback: (_, value) => { if (value && rxFifo.Count > 0) { rxBlinkPending = true; } })
                .WithFlag(1, out txdmae, name: "TXDMAE - Transmit DMA enable",
                    changeCallback: (_, value) => { if (value) { txBlinkPending = true; } })
                .WithFlag(2, out dmaOnErr, name: "DMAONERR - DMA on error")
                .WithReservedBits(3, 13)
                ;

            Registers.InterruptFIFOLevel.Define(this, 0b010010)
                .WithValueField(0, 3, out transmitInterruptFifoLevelSelect, name: "TXIFLSEL - Transmit interrupt FIFO level select",
                    changeCallback: (_, __) => UpdateInterruptsLocked(Now()))
                .WithValueField(3, 3, out receiveInterruptFifoLevelSelect, name: "RXIFLSEL - Receive interrupt FIFO level select",
                    changeCallback: (_, __) => UpdateInterruptsLocked(Now()))
                .WithReservedBits(6, 10)
                ;

            Registers.InterruptClear.Define(this)
                .WithFlags(0, 11, FieldMode.Write, writeCallback: (interrupt, _, newValue) => { if (newValue) ClearInterrupt(interrupt); })
                .WithReservedBits(11, 5)
                ;

            Registers.ReceiveStatus.Define(this)
                .WithFlag(0, FieldMode.Read, name: "FE - Framing error", valueProviderCallback: _ => (rsrErrorFlags & 1u) != 0)
                .WithFlag(1, FieldMode.Read, name: "PE - Parity error", valueProviderCallback: _ => (rsrErrorFlags & 2u) != 0)
                .WithFlag(2, FieldMode.Read, name: "BE - Break error", valueProviderCallback: _ => (rsrErrorFlags & 4u) != 0)
                .WithFlag(3, FieldMode.Read, name: "OE - Overrun error", valueProviderCallback: _ => overrunSticky)
                .WithFlags(4, 4, FieldMode.Write, writeCallback: (_, __, ___) => { ClearReceiveStatus(); })
                ;

            Registers.MaskedInterruptStatus.Define(this)
                .WithValueField(0, 11, FieldMode.Read, name: "Masked interrupt status", valueProviderCallback: _ => MaskedInterruptStatus)
                .WithReservedBits(11, 5)
                ;

            Registers.UARTPeriphID0.DefineMany(this, 4, (register, idx) =>
            {
                register.WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => peripheralID[idx])
                    .WithReservedBits(8, 8);
            }, name: "Peripheral identification registers n");

            Registers.UARTPCellID0.DefineMany(this, 4, (register, idx) =>
            {
                register.WithValueField(0, 8, FieldMode.Read, valueProviderCallback: _ => primeCellID[idx])
                    .WithReservedBits(8, 8);
            }, name: "PrimeCell identification registers n");
        }

        private void ClearReceiveStatus()
        {
            rsrErrorFlags = 0;
            overrunSticky = false;
            interruptRawStatuses[(int)Interrupts.FramingError] = false;
            interruptRawStatuses[(int)Interrupts.ParityError] = false;
            interruptRawStatuses[(int)Interrupts.BreakError] = false;
            interruptRawStatuses[(int)Interrupts.OverrunError] = false;
        }

        // A write of LCR_H applies the pending IBRD. FEN 1 -> 0 flushes
        // the RX FIFO. The write callback of FEN fires on every write of
        // LCR_H, also when FEN itself does not change.
        private void OnLineControlWritten(bool oldFen, bool newFen)
        {
            integerBaudRate = pendingIntegerBaudRate;
            if (!newFen && oldFen)
            {
                rxFifo.Clear();
            }
            UpdateInterruptsLocked(Now());
        }

        private void StartBreakLocked()
        {
            if (!uartEnable.Value || !transmitEnable.Value || shiftActive)
            {
                return;
            }
            shiftChar = 0;
            shiftActive = true;
            txEndNs = LineValid() ? Now() + (ulong)Math.Round(10.0 * (double)Divisor() * 1e9 / (4.0 * ClkPeri())) : ulong.MaxValue;
            UpdateInterruptsLocked(Now());
        }

        private uint ReadDataRegister()
        {
            if (rxFifo.Count == 0)
            {
                lastReadErrorFlags = 0;
                return 0;
            }
            var entry = rxFifo.Dequeue();
            lastReadErrorFlags = (entry >> 8) & 0xFu;
            rsrErrorFlags = entry & 0xF00u;
            if (overrunSticky)
            {
                rsrErrorFlags |= 1u << 11;
            }
            UpdateInterruptsLocked(Now());
            return entry;
        }

        private void WriteDataRegister(uint value)
        {
            if (txFifo.Count >= FifoCapacity())
            {
                return; // a write to a full FIFO is ignored
            }
            ++transmitRequests;
            txFifo.Enqueue((byte)(value & WordMask()));
            StartTxLocked(Now());
            UpdateInterruptsLocked(Now());
        }

        private uint InterruptMask => Renode.Utilities.BitHelper.GetValueFromBitsArray(interruptMasks);

        private uint MaskedInterruptStatus => RawInterruptStatus & InterruptMask;

        private uint RawInterruptStatus => Renode.Utilities.BitHelper.GetValueFromBitsArray(interruptRawStatuses);

        private IFlagRegisterField breakFlag;
        private IFlagRegisterField ctsEnable;
        private IFlagRegisterField dmaOnErr;
        private IFlagRegisterField dmaRxEnable;
        private IFlagRegisterField enableFifoBuffers;
        private IFlagRegisterField evenParitySelect;
        private ulong fractionalBaudRate;
        private ulong integerBaudRate;
        private ulong pendingIntegerBaudRate;
        private IFlagRegisterField loopbackEnable;
        private IFlagRegisterField parityEnable;
        private IFlagRegisterField receiveEnable;
        private IValueRegisterField receiveInterruptFifoLevelSelect;
        private IFlagRegisterField rtsEnable;
        private IFlagRegisterField rtsFlag;
        private IFlagRegisterField stickParitySelect;
        private IFlagRegisterField transmitEnable;
        private IValueRegisterField transmitInterruptFifoLevelSelect;
        private IFlagRegisterField twoStopBitsSelect;
        private IFlagRegisterField txdmae;
        private IFlagRegisterField uartEnable;
        private IEnumRegisterField<WordLength> wordLength;

        private readonly bool[] interruptMasks;
        private readonly bool[] interruptRawStatuses;
        private readonly uint[] peripheralID;
        private readonly uint[] primeCellID;
        private readonly Queue<byte> txFifo;
        private readonly Queue<uint> rxFifo;
        private readonly Queue<RxPending> rxPending;
        private readonly LimitTimer eventTimer;
        private readonly IMachine machine;
        private readonly RpGpioBase gpio;
        private readonly int id;
        private readonly IRPClocks clocks;

        private bool shiftActive;
        private byte shiftChar;
        private ulong txEndNs;
        private ulong lineFreeNs;
        private ulong lastRxArrivalNs;
        private ulong lastRxEndNs;
        private int prevRxLevel;
        private int prevTxLevel;
        private uint rsrErrorFlags;
        private uint lastReadErrorFlags;
        private bool overrunSticky;
        private bool overrunNext;
        private bool rxBlinkPending;
        private bool txBlinkPending;
        private ulong receivedCharacters;
        private ulong transmitRequests;

        private const uint InterruptsCount = 11;
        private const int TransmitRequestLine = 0;
        private const int ReceiveRequestLine = 1;

        private struct RxPending
        {
            public RxPending(byte character, uint errorFlags, ulong arrivalNs)
            {
                Character = character;
                ErrorFlags = errorFlags;
                ArrivalNs = arrivalNs;
            }
            public byte Character;
            public uint ErrorFlags;
            public ulong ArrivalNs;
        }

        private enum Interrupts
        {
            ModemRingIndicator,
            ModemClearToSend,
            ModemDataCarrierDetect,
            ModemDataSetReady,
            Receive,
            Transmit,
            ReceiveTimeout,
            FramingError,
            ParityError,
            BreakError,
            OverrunError,
        }

        private enum Registers : long
        {
            Data = 0x000,
            ReceiveStatus = 0x004,
            Flag = 0x018,
            IrDALowPowerCounter = 0x020,
            IntegerBaudRate = 0x024,
            FractionalBaudRate = 0x028,
            LineControl = 0x02c,
            Control = 0x030,
            InterruptFIFOLevel = 0x034,
            InterruptMask = 0x038,
            RawInterruptStatus = 0x03c,
            MaskedInterruptStatus = 0x040,
            InterruptClear = 0x044,
            DMAControl = 0x048,
            UARTPeriphID0 = 0xFE0,
            UARTPeriphID1 = 0xFE4,
            UARTPeriphID2 = 0xFE8,
            UARTPeriphID3 = 0xFEC,
            UARTPCellID0 = 0xFF0,
            UARTPCellID1 = 0xFF4,
            UARTPCellID2 = 0xFF8,
            UARTPCellID3 = 0xFFC
        }

        private enum WordLength
        {
            FiveBits = 0,
            SixBits,
            SevenBits,
            EightBits,
        }
    }
}
