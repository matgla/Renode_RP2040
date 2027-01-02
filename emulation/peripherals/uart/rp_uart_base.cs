/**
 * rp_uart_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Extensions;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;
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
    // Time is lazy: every register access and every event of the timer
    // advances the transmitter and the line queue to the current virtual time.
    // A character takes 1 + WLEN + parity + stop bits, one bit is
    // (64 * IBRD + FBRD) / (4 * clk_peri) long. IBRD works after a write
    // of LCR_H, FBRD at once. Characters from WriteChar wait in a line
    // queue and arrive one per character time; the first on an idle line
    // arrives at once. RX and TX FIFOs have 32 places, 1 without FEN.
    // Interrupts follow transitions of the level at the trigger, ICR
    // clears them only. DMA requests are the stored characters and the
    // free places, none without the enable bit or UARTEN, TX also none
    // without TXE.
    //
    // Pins: TX carries every bit of a character and is low in a break. Its
    // edges are planned when the character starts and driven later with their
    // own times (IPinEdgeSource): before somebody looks at the pins and at the
    // end of a quantum. RX collects edges with their times and samples every
    // bit once, in the middle, when the line is known up to there. This
    // happens on register accesses and at the end of a quantum, so an
    // interrupt of a character from the pins may come one quantum late.
    // Characters from WriteChar are accepted whatever the pin does. RTS
    // follows CR.RTS, or the level of the RX FIFO with RTSEN. CTS stops the
    // transmitter with CTSEN.
    //
    // Locks: the clock source calls OnEventTimer with its own lock held, GPIO
    // calls OnLevelChanged with the lock of the pins and the DMA reads the
    // level of a request with its own. innerLock is therefore a leaf: with it
    // held the model never touches the clock source, the pins, IRQ, the DMA
    // or CharReceived. Methods named *Locked only change the state,
    // Notify applies it afterwards.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord | AllowedTranslation.DoubleWordToByte)]
    public abstract class RpUartBase : UARTBase, IRP2040Peripheral, IBytePeripheral, IWordPeripheral, IProvidesRegisterCollection<DoubleWordRegisterCollection>, IDataRequestSource, IPinEdgeSource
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
            transmitted = new Queue<byte>();
            txEdges = new Queue<PinEdge>();
            rxEdges = new Queue<PinEdge>();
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
                gpio.SubscribeOnReset(UpdateCts);
                gpio.SubscribeOnReset(TakeRxPins);
                gpio.LevelsChanging += OnLevelsChanging;
                gpio.LevelChanged += OnLevelChanged;
                gpio.AddEdgeSource(this);
                machine.LocalTimeSource.SyncHook += OnQuantumEnd;
            }
            if (clocks != null)
            {
                clkPeri = clocks.PeripheralClockFrequency;
                clocks.OnPeripheralChange(OnPeripheralClockChange);
            }
            DefineRegisters();
            Reset();
        }

        // Takes the lock of the clock source, never call it with innerLock held
        private ulong ReadTime()
        {
            return machine.ClockSource.CurrentValue.TotalNanoseconds;
        }

        private ulong Divisor()
        {
            return 64 * integerBaudRate + fractionalBaudRate;
        }

        private bool LineValid()
        {
            return Divisor() != 0 && clkPeri != 0;
        }

        // Nanoseconds of one character at the divisors of now
        private ulong CharacterDurationNs()
        {
            if (!LineValid())
            {
                return ulong.MaxValue;
            }
            var bits = 1 + 5 + (int)wordLength.Value + (parityEnable.Value ? 1 : 0) + (twoStopBitsSelect.Value ? 2 : 1);
            return (ulong)Math.Round(bits * (double)Divisor() * 1e9 / (4.0 * clkPeri));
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
                return 0;
            }
            switch ((int)transmitInterruptFifoLevelSelect.Value)
            {
                case 0: return 4;
                case 1: return 8;
                case 2: return 16;
                case 3: return 24;
                case 4: return 28;
                default: return -1; // reserved levels never interrupt
            }
        }

        private int WordMask()
        {
            return (1 << ((int)wordLength.Value + 5)) - 1;
        }

        // Brings the state to the time of an access or an event
        private void AdvanceLocked(ulong time)
        {
            // Another thread may have been faster
            now = Math.Max(now, time);
            if (Interlocked.Exchange(ref ctsEdge, 0) != 0 && !loopbackEnable.Value)
            {
                interruptRawStatuses[(int)Interrupts.ModemClearToSend] = true;
            }
            if (shiftActive && txEndNs == ulong.MaxValue && LineValid())
            {
                txEndNs = now + CharacterDurationNs();
                PlanCharacterLocked(now);
            }
            while (shiftActive && txEndNs <= now)
            {
                var end = txEndNs;
                shiftActive = false;
                if (loopbackEnable.Value)
                {
                    DeliverRxLocked(shiftChar, 0, end);
                }
                else
                {
                    transmitted.Enqueue(shiftChar);
                }
                // From the end of the last one, so a late event makes no gap
                StartTxLocked(end);
            }
            if (breakActive && !breakLooped && loopbackEnable.Value && now >= BreakLoopNs())
            {
                breakLooped = true;
                DeliverRxLocked(0, BreakFlags(), now);
            }
            AdvanceRxLocked();
            UpdateLocked();
        }

        private void StartTxLocked(ulong start)
        {
            if (shiftActive)
            {
                return;
            }
            start = Math.Max(start, gpio?.ObservedTime ?? 0);
            var wasBreak = breakActive;
            breakActive = breakFlag.Value && uartEnable.Value && transmitEnable.Value;
            if (breakActive)
            {
                if (!wasBreak)
                {
                    breakStartNs = start;
                    breakLooped = false;
                    PlanEdgeLocked(start, false);
                }
                return;
            }
            if (wasBreak)
            {
                // The line is high for one bit before the next character
                lineHighNs = start + (LineValid() ? BitDurationNs() : 0);
                PlanEdgeLocked(start, true);
            }
            if (txFifo.Count == 0 || !uartEnable.Value || !transmitEnable.Value || CtsBlocks())
            {
                return;
            }
            shiftChar = txFifo.Dequeue();
            shiftActive = true;
            txEndNs = ulong.MaxValue;
            if (LineValid())
            {
                start = Math.Max(start, lineHighNs);
                txEndNs = start + CharacterDurationNs();
                PlanCharacterLocked(start);
            }
            UpdateLocked();
        }

        // Edges of the TX pin for the character in the shift register
        private void PlanCharacterLocked(ulong start)
        {
            var bit = BitNs();
            var bits = 5 + (int)wordLength.Value;
            PlanEdgeLocked(start, false);
            var ones = 0;
            for (var i = 0; i < bits; ++i)
            {
                var level = (shiftChar >> i & 1) != 0;
                ones += level ? 1 : 0;
                PlanEdgeLocked(start + (ulong)Math.Round((i + 1) * bit), level);
            }
            if (parityEnable.Value)
            {
                PlanEdgeLocked(start + (ulong)Math.Round((bits + 1) * bit), ParityLevel(ones));
                ++bits;
            }
            PlanEdgeLocked(start + (ulong)Math.Round((bits + 1) * bit), true);
        }

        private bool ParityLevel(int ones)
        {
            return stickParitySelect.Value ? !evenParitySelect.Value : (ones & 1) != 0 == evenParitySelect.Value;
        }

        private void PlanEdgeLocked(ulong time, bool level)
        {
            if (level != plannedTx)
            {
                plannedTx = level;
                txEdges.Enqueue(new PinEdge(time, level));
                hasTxEdges = true;
            }
        }

        // IPinEdgeSource. The state is brought to the limit first, a waiting character may start before it. What else
        // happened until then, interrupts and characters, is told by the event that is armed for it
        public bool HasEdges => hasTxEdges || shiftActive;

        public bool FindEdge(ulong limit, out ulong time)
        {
            lock (innerLock)
            {
                AdvanceLocked(limit);
                time = txEdges.Count > 0 ? txEdges.Peek().Time : ulong.MaxValue;
                edgeLimit = limit;
                return time <= limit;
            }
        }

        public void DriveEdge()
        {
            var pins = gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_TX));
            var observed = false;
            for (var mask = pins; mask != 0 && !observed; mask &= mask - 1)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(mask);
                observed = gpio.IsPinWatched(pin) || gpio.IsPinRead(pin);
            }
            PinEdge edge;
            bool rose = false, fell = false, changed;
            lock (innerLock)
            {
                if (txEdges.Count == 0)
                {
                    return; // a reset was faster
                }
                var before = drivenTx;
                do
                {
                    // Nobody reacts to the single edges, the last level is enough
                    edge = txEdges.Dequeue();
                    rose |= edge.Level;
                    fell |= !edge.Level;
                }
                while (!observed && txEdges.Count > 0 && txEdges.Peek().Time <= edgeLimit);
                drivenTx = edge.Level;
                changed = drivenTx != before;
                hasTxEdges = txEdges.Count > 0;
            }
            if (!observed && pins != 0)
            {
                gpio.LatchEdges(rose ? pins : 0, fell ? pins : 0);
            }
            if (changed)
            {
                for (var mask = pins; mask != 0; mask &= mask - 1)
                {
                    gpio.DrivePinAt(edge.Time, System.Numerics.BitOperations.TrailingZeroCount(mask), edge.Level, true, Func(RpGpioFunction.UART0_TX));
                }
            }
        }

        // Samples the line of the RX pin up to a time up to which all its edges are known
        private void DecodeLocked(ulong known)
        {
            while (true)
            {
                var sample = rxActive ? rxStartNs + (ulong)Math.Round((rxBit + 0.5) * rxBitNs) : ulong.MaxValue;
                if (rxEdges.Count > 0 && rxEdges.Peek().Time <= Math.Min(sample, known))
                {
                    var edge = rxEdges.Dequeue();
                    var falling = rxLevel && !edge.Level;
                    rxLevel = edge.Level;
                    // A character that starts while the receiver is off is lost, loopback disconnects the pin
                    if (falling && !rxActive && uartEnable.Value && receiveEnable.Value && !loopbackEnable.Value && LineValid())
                    {
                        rxActive = true;
                        rxStartNs = edge.Time;
                        rxBitNs = BitNs();
                        rxBit = 0;
                        rxShift = 0;
                    }
                    continue;
                }
                if (!rxActive || sample > known)
                {
                    break;
                }
                SampleLocked(sample);
            }
            rxPinActive = rxActive || rxEdges.Count > 0;
        }

        private void SampleLocked(ulong time)
        {
            var bits = 5 + (int)wordLength.Value;
            var stop = bits + 1 + (parityEnable.Value ? 1 : 0);
            if (rxBit == 0 && rxLevel || loopbackEnable.Value)
            {
                rxActive = false; // too short for a start bit
                return;
            }
            if (rxBit < stop)
            {
                rxShift |= rxLevel && rxBit > 0 ? 1u << rxBit - 1 : 0;
                ++rxBit;
                return;
            }
            // The character comes in the middle of the last stop bit, [HW Q3]. The level of a second one does not matter, [HW Q12]
            if (rxBit == stop)
            {
                rxStopHigh = rxLevel;
                if (twoStopBitsSelect.Value)
                {
                    ++rxBit;
                    return;
                }
            }
            rxActive = false;
            var character = (byte)(rxShift & (1u << bits) - 1);
            uint flags = rxStopHigh ? 0 : FramingErrorFlag;
            if (parityEnable.Value && (rxShift >> bits & 1) != 0 != ParityLevel(System.Numerics.BitOperations.PopCount(character)))
            {
                flags |= ParityErrorFlag;
            }
            if (!rxStopHigh && rxShift == 0)
            {
                flags |= BreakErrorFlag;
            }
            if (rxPending.Count > 0 && !mixedReceiveReported)
            {
                mixedReceiveReported = true;
                mixedReceive = true;
            }
            // One that has started is received also when the receiver is off now
            DeliverRxLocked(character, flags, time, started: true);
        }

        // CTS high blocks the next character while CTSEN is set. Without a CTS
        // pin the line is low. Loopback connects RTS to CTS, a set bit is low.
        private bool CtsBlocks()
        {
            return ctsEnable.Value && !CtsFlag();
        }

        private bool CtsFlag()
        {
            return loopbackEnable.Value ? rtsFlag.Value : !ctsHigh;
        }

        private ulong BreakLoopNs()
        {
            return LineValid() ? breakStartNs + CharacterDurationNs() : ulong.MaxValue;
        }

        // FE and BE, with odd parity PE too: 0x500 and 0x700 in DR
        private uint BreakFlags()
        {
            return FramingErrorFlag | BreakErrorFlag | (parityEnable.Value && !evenParitySelect.Value ? ParityErrorFlag : 0);
        }

        private void AdvanceRxLocked()
        {
            while (rxPending.Count > 0 && rxPending.Peek().ArrivalNs <= now)
            {
                var pending = rxPending.Dequeue();
                DeliverRxLocked(pending.Character, pending.ErrorFlags, pending.ArrivalNs);
            }
        }

        private void DeliverRxLocked(byte character, uint errorFlags, ulong time, bool started = false)
        {
            if (!started && (!uartEnable.Value || !receiveEnable.Value))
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
                UpdateLocked();
                return;
            }
            uint entry = (uint)(character & WordMask()) | errorFlags << 8;
            if (overrunNext)
            {
                entry |= OverrunErrorFlag << 8;
                overrunNext = false;
            }
            rxFifo.Enqueue(entry);
            ++receivedCharacters;
            if ((errorFlags & FramingErrorFlag) != 0)
            {
                interruptRawStatuses[(int)Interrupts.FramingError] = true;
            }
            if ((errorFlags & ParityErrorFlag) != 0)
            {
                interruptRawStatuses[(int)Interrupts.ParityError] = true;
            }
            if ((errorFlags & BreakErrorFlag) != 0)
            {
                interruptRawStatuses[(int)Interrupts.BreakError] = true;
            }
            lastRxEndNs = time;
            interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = false;
            UpdateLocked();
        }

        // RXRIS and TXRIS are set when their condition becomes true and cleared
        // when it becomes false, also when IFLS or FEN changes the trigger
        private void UpdateLocked()
        {
            var atRxTrigger = rxFifo.Count >= RxTrigger();
            if (atRxTrigger != wasAtRxTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Receive] = atRxTrigger;
                wasAtRxTrigger = atRxTrigger;
            }
            var atTxTrigger = txFifo.Count <= TxTrigger();
            if (atTxTrigger != wasAtTxTrigger)
            {
                interruptRawStatuses[(int)Interrupts.Transmit] = atTxTrigger;
                wasAtTxTrigger = atTxTrigger;
            }

            if (rxFifo.Count == 0)
            {
                interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = false;
            }
            else if (now >= TimeoutNs())
            {
                interruptRawStatuses[(int)Interrupts.ReceiveTimeout] = true;
            }

            // The DMA reads the levels itself, it only has to be told when there is more to do
            var requests = ReceiveRequests();
            rxRequestPending |= requests > lastRxRequests;
            lastRxRequests = requests;
            requests = TransmitRequests();
            txRequestPending |= requests > lastTxRequests;
            lastTxRequests = requests;
        }

        // Time of the next receive timeout, MaxValue when it does not count.
        // RTIM enables it, not only its interrupt.
        private ulong TimeoutNs()
        {
            return interruptMasks[(int)Interrupts.ReceiveTimeout] && !interruptRawStatuses[(int)Interrupts.ReceiveTimeout]
                && uartEnable.Value && rxFifo.Count > 0 && LineValid()
                ? lastRxEndNs + 32 * BitDurationNs() : ulong.MaxValue;
        }

        private int ReceiveRequests()
        {
            return dmaRxEnable.Value && uartEnable.Value && !(dmaOnErr.Value && ErrorInterruptSet()) ? rxFifo.Count : 0;
        }

        private int TransmitRequests()
        {
            return txdmae.Value && uartEnable.Value && transmitEnable.Value ? FifoCapacity() - txFifo.Count : 0;
        }

        private double BitNs()
        {
            return (double)Divisor() * 1e9 / (4.0 * clkPeri);
        }

        private ulong BitDurationNs()
        {
            return LineValid() ? (ulong)Math.Round((double)Divisor() * 1e9 / (4.0 * clkPeri)) : ulong.MaxValue;
        }

        // Runs an operation under the lock, advancing the line first
        // synchronizePins: the operation changes what the receiver does with the line, so it has to be known up to now.
        // driveEdges: reads leave it to those who look at the pins and to the end of the quantum, software polls FR all the time
        private T WithAdvance<T>(Func<T> operation, bool synchronizePins = false, bool driveEdges = true)
        {
            T result;
            var time = ReadTime();
            var known = (rxPinActive || synchronizePins) && gpio != null && gpio.SimulatePins(time);
            lock (innerLock)
            {
                AdvanceLocked(time);
                if (known)
                {
                    DecodeLocked(time);
                }
                result = operation();
                StartTxLocked(now);
                // A character of the operation may be due at once
                AdvanceLocked(now);
                time = now;
            }
            if (driveEdges && hasTxEdges)
            {
                gpio?.DriveEdges(time);
            }
            UpdatePins();
            Notify();
            return result;
        }

        private void Advance()
        {
            WithAdvance(() => 0);
        }

        private void OnQuantumEnd(TimeInterval _)
        {
            if (hasTxEdges || rxPinActive)
            {
                Advance();
            }
        }

        // Called with the lock of the clock source
        private void OnEventTimer()
        {
            var time = ReadTime();
            bool pinsChanged;
            lock (innerLock)
            {
                armedNs = ulong.MaxValue;
                AdvanceLocked(time);
                StartTxLocked(now);
                pinsChanged = RtsLevel() != drivenRts;
            }
            if (pinsChanged)
            {
                // Other threads use the clock source with the lock of the pins held
                machine.LocalTimeSource.ExecuteInNearestSyncedState(_ => UpdatePins());
            }
            Notify();
        }

        private void OnPeripheralClockChange(long frequency)
        {
            var time = ReadTime();
            lock (innerLock)
            {
                // The present character keeps its end
                AdvanceLocked(time);
                clkPeri = (ulong)frequency;
                AdvanceLocked(now);
            }
            Notify();
        }

        // Applies the state outside of innerLock: characters, DMA requests, the
        // timer and IRQ. One thread at a time does it, until nothing is left: a
        // second thread, or a call from inside of a callback, leaves its work
        // to the first one. So nobody waits here and the order is kept.
        private void Notify()
        {
            UpdateIrq();
            if (mixedReceive)
            {
                mixedReceive = false;
                this.Log(LogLevel.Warning, "Characters come from the RX pin and from WriteChar at the same time, both are received");
            }
            lock (innerLock)
            {
                if (notifying)
                {
                    return;
                }
                notifying = true;
            }
            var finished = false;
            try
            {
                while (true)
                {
                    byte? character = null;
                    bool receiveRequest, transmitRequest, arm;
                    ulong next;
                    lock (innerLock)
                    {
                        if (transmitted.Count > 0)
                        {
                            character = transmitted.Dequeue();
                        }
                        receiveRequest = rxRequestPending;
                        transmitRequest = txRequestPending;
                        rxRequestPending = false;
                        txRequestPending = false;
                        next = NextEventNs();
                        arm = next != armedNs;
                        armedNs = next;
                        if (!character.HasValue && !receiveRequest && !transmitRequest && !arm)
                        {
                            notifying = false;
                            finished = true;
                            return;
                        }
                    }
                    if (arm)
                    {
                        ArmTimer(next);
                    }
                    if (character.HasValue)
                    {
                        TransmitCharacter(character.Value);
                    }
                    if (receiveRequest)
                    {
                        DMAReceiveRequest.Blink();
                    }
                    if (transmitRequest)
                    {
                        DMATransmitRequest.Blink();
                    }
                }
            }
            finally
            {
                if (!finished)
                {
                    lock (innerLock)
                    {
                        notifying = false;
                    }
                }
            }
        }

        // The last thread that sets the line checks it again, so an old value never stays
        private void UpdateIrq()
        {
            while (true)
            {
                bool level;
                lock (innerLock)
                {
                    level = MaskedInterruptStatus != 0;
                }
                IRQ.Set(level);
                lock (innerLock)
                {
                    if (level == (MaskedInterruptStatus != 0))
                    {
                        return;
                    }
                }
            }
        }

        private ulong NextEventNs()
        {
            var next = shiftActive ? txEndNs : ulong.MaxValue;
            if (rxPending.Count > 0)
            {
                next = Math.Min(next, rxPending.Peek().ArrivalNs);
            }
            if (breakActive && !breakLooped && loopbackEnable.Value)
            {
                next = Math.Min(next, BreakLoopNs());
            }
            return Math.Min(next, TimeoutNs());
        }

        private void ArmTimer(ulong next)
        {
            machine.ClockSource.ExecuteInLock(() =>
            {
                eventTimer.Enabled = false;
                if (next == ulong.MaxValue)
                {
                    return;
                }
                var time = ReadTime();
                eventTimer.Limit = next > time ? next - time : 1;
                eventTimer.Value = 0;
                eventTimer.Enabled = true;
            });
        }

        private static bool ChangesReceiver(long offset)
        {
            return offset >= (long)Registers.IntegerBaudRate && offset <= (long)Registers.Control;
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) ^ value);
                return 0;
            }, ChangesReceiver(offset));
        }

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) | value);
                return 0;
            }, ChangesReceiver(offset));
        }

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value)
        {
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, RegistersCollection.Read(offset) & ~value);
                return 0;
            }, ChangesReceiver(offset));
        }

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset), driveEdges: false);
        }

        [ConnectionRegion("SET")]
        public virtual uint ReadDoubleWordSet(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset), driveEdges: false);
        }

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset)
        {
            return WithAdvance(() => RegistersCollection.Read(offset), driveEdges: false);
        }

        public long Size => 0x1000;

        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        public int GetRequestLevel(int line)
        {
            // The DMA may hold its own lock. Every event up to now has been
            // handled by the timer, so the time is not needed.
            lock (innerLock)
            {
                return line == ReceiveRequestLine ? ReceiveRequests() : TransmitRequests();
            }
        }

        private bool ErrorInterruptSet()
        {
            return interruptRawStatuses[(int)Interrupts.FramingError] || interruptRawStatuses[(int)Interrupts.ParityError]
                || interruptRawStatuses[(int)Interrupts.BreakError] || interruptRawStatuses[(int)Interrupts.OverrunError];
        }

        public ulong GetRequestTotal(int line)
        {
            lock (innerLock)
            {
                return line == ReceiveRequestLine ? receivedCharacters : transmitRequests;
            }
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
            return WithAdvance(() => RegistersCollection.Read(offset), driveEdges: false);
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            if (offset == (long)Registers.Data)
            {
                value = (byte)value; // the DMA copies a byte to all lanes
            }
            WithAdvance(() =>
            {
                RegistersCollection.Write(offset, value);
                return 0;
            }, ChangesReceiver(offset));
        }

        public override void Reset()
        {
            base.Reset();
            var time = ReadTime();
            var rxHigh = ReadRxPins();
            lock (innerLock)
            {
                RegistersCollection.Reset();
                now = time;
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
                lastRxEndNs = 0;
                breakActive = false;
                breakLooped = false;
                breakStartNs = 0;
                lineHighNs = 0;
                transmitted.Clear();
                txEdges.Clear();
                hasTxEdges = false;
                plannedTx = drivenTx;
                PlanEdgeLocked(time, true);
                rxEdges.Clear();
                rxLevel = rxHigh;
                lastRxEdgeNs = 0;
                rxActive = false;
                rxPinActive = false;
                mixedReceive = false;
                mixedReceiveReported = false;
                wasAtRxTrigger = false;
                wasAtTxTrigger = true;
                lastRxRequests = 0;
                lastTxRequests = 0;
                rxRequestPending = false;
                txRequestPending = false;
                ctsEdge = 0;
                lastReadErrorFlags = 0;
                rsrErrorFlags = 0;
                overrunSticky = false;
                overrunNext = false;
                receivedCharacters = 0;
                transmitRequests = 0;
            }
            DMAReceiveRequest.Unset();
            DMATransmitRequest.Unset();
            UpdateCts();
            gpio?.DriveEdges(time);
            UpdatePins();
            Notify();
        }

        public override uint BaudRate
        {
            get
            {
                lock (innerLock)
                {
                    return LineValid() ? (uint)(4 * clkPeri / Divisor()) : 0;
                }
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
            // The RX FIFO is handled by WriteChar, the queue of the base class stays empty
        }

        protected override void QueueEmptied()
        {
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
            WithAdvance(() =>
            {
                var arrival = Math.Max(now, lineFreeNs);
                rxPending.Enqueue(new RxPending(character, errorFlags, arrival));
                lineFreeNs = arrival + (LineValid() ? CharacterDurationNs() : 0);
                return 0;
            });
        }

        // A frame from outside with framing and parity errors, without pins.
        public void WriteFrame(byte character, bool framingError, bool parityError)
        {
            var flags = (framingError ? FramingErrorFlag : 0) | (parityError ? ParityErrorFlag : 0);
            EnqueueLine(character, flags);
        }

        // A break on the line: one character 0x500, 0x700 with odd parity.
        public void SendBreakToReceiver()
        {
            uint flags;
            lock (innerLock)
            {
                flags = BreakFlags();
            }
            EnqueueLine(0, flags);
        }

        private void ClearInterrupt(int interrupt)
        {
            // A set timeout comes again 32 bits later, one that still counts is not restarted, [HW Q6]
            if (interrupt == (int)Interrupts.ReceiveTimeout && interruptRawStatuses[interrupt])
            {
                lastRxEndNs = now;
            }
            interruptRawStatuses[interrupt] = false;
        }

        private RpGpioFunction Func(RpGpioFunction baseFunction)
        {
            return (RpGpioFunction)((int)baseFunction + 4 * id);
        }

        private void OnFunctionChange(int pin, RpGpioFunction function)
        {
            if (function == Func(RpGpioFunction.UART0_TX) || function == Func(RpGpioFunction.UART0_RTS))
            {
                bool level;
                lock (innerLock)
                {
                    level = function == Func(RpGpioFunction.UART0_TX) ? drivenTx : drivenRts;
                }
                gpio.DrivePin(pin, level, true, function);
            }
            UpdateCts();
            TakeRxPins();
        }

        // A new RX pin is no edge: without a driver it is low, which must not look like a break
        private void TakeRxPins()
        {
            var mask = gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_RX));
            if (mask == rxPins)
            {
                return;
            }
            var high = ReadRxPins();
            lock (innerLock)
            {
                rxPins = mask;
                rxEdges.Clear();
                rxLevel = high;
                rxActive = false;
                rxPinActive = false;
            }
        }

        // The line is high without a pin
        private bool ReadRxPins()
        {
            var mask = gpio?.GetFunctionBitmask(Func(RpGpioFunction.UART0_RX)) ?? 0;
            return mask == 0 || (gpio.GetGpioStateBitmap() & mask) != 0;
        }

        // Without the lock of the pins, so the time of the core can be asked here
        private void OnLevelsChanging()
        {
            if (rxPins != 0)
            {
                levelChangeNs = RpGpioBase.ChangeTime ?? CoreTime();
            }
        }

        private ulong CoreTime()
        {
            if (machine.SystemBus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU core)
            {
                core.SyncTime();
                return core.TimeHandle.TotalElapsedTime.TotalNanoseconds;
            }
            return machine.LocalTimeSource.ElapsedVirtualTime.TotalNanoseconds;
        }

        // Called with the lock of the pins held, so the transmitter waits for the end of the quantum
        private void OnLevelChanged(int pin, bool value)
        {
            if ((rxPins >> pin & 1UL) != 0)
            {
                var high = ReadRxPins();
                var time = RpGpioBase.ChangeTime ?? levelChangeNs;
                lock (innerLock)
                {
                    // Not before the last one: a register of the pins may have changed it without OnLevelsChanging
                    lastRxEdgeNs = Math.Max(lastRxEdgeNs, time);
                    rxEdges.Enqueue(new PinEdge(lastRxEdgeNs, high));
                    rxPinActive = true;
                }
            }
            if ((gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_CTS)) >> pin & 1UL) != 0)
            {
                UpdateCts();
            }
        }

        private void UpdateCts()
        {
            var high = gpio != null && (gpio.GetGpioStateBitmap() & gpio.GetFunctionBitmask(Func(RpGpioFunction.UART0_CTS))) != 0;
            if (high == ctsHigh)
            {
                return;
            }
            ctsHigh = high;
            Interlocked.Exchange(ref ctsEdge, 1);
            machine.LocalTimeSource.ExecuteInNearestSyncedState(_ => Advance());
        }

        // With RTSEN the pin is high from the trigger of the RX FIFO on, CR.RTS has no effect, [HW Q16]
        private bool RtsLevel()
        {
            return rtsEnable.Value ? rxFifo.Count >= RxTrigger() : !rtsFlag.Value;
        }

        // Like UpdateIrq, the last thread checks the levels again
        private void UpdatePins()
        {
            while (true)
            {
                bool rts;
                lock (innerLock)
                {
                    rts = RtsLevel();
                    if (rts == drivenRts)
                    {
                        return;
                    }
                    drivenRts = rts;
                }
                DrivePins(RpGpioFunction.UART0_RTS, rts);
            }
        }

        private void DrivePins(RpGpioFunction function, bool level)
        {
            if (gpio == null)
            {
                return;
            }
            for (var mask = gpio.GetFunctionBitmask(Func(function)); mask != 0; mask &= mask - 1)
            {
                gpio.DrivePin(System.Numerics.BitOperations.TrailingZeroCount(mask), level, true, Func(function));
            }
        }

        private void DefineRegisters()
        {
            Registers.Data.Define(this)
                .WithValueField(0, 8, name: "DATA - Receive (read) / Transmit (write) data character",
                    valueProviderCallback: _ => ReadDataRegister(),
                    writeCallback: (_, newValue) => WriteDataRegister((uint)newValue))
                .WithFlag(8, FieldMode.Read, name: "FE - Framing error", valueProviderCallback: _ => (lastReadErrorFlags & FramingErrorFlag) != 0)
                .WithFlag(9, FieldMode.Read, name: "PE - Parity error", valueProviderCallback: _ => (lastReadErrorFlags & ParityErrorFlag) != 0)
                .WithFlag(10, FieldMode.Read, name: "BE - Break error", valueProviderCallback: _ => (lastReadErrorFlags & BreakErrorFlag) != 0)
                .WithFlag(11, FieldMode.Read, name: "OE - Overrun error", valueProviderCallback: _ => (lastReadErrorFlags & OverrunErrorFlag) != 0)
                .WithReservedBits(12, 4)
                ;

            Registers.Control.Define(this, 0x300)
                .WithFlag(0, out uartEnable, name: "UARTEN - UART enable")
                .WithTaggedFlag("SIREN - SIR enable", 1)
                .WithTaggedFlag("SIRLP - IrDA SIR low power mode", 2)
                .WithFlags(3, 4, name: "Vendor specific")
                .WithFlag(7, out loopbackEnable, name: "LBE - Loop back enable")
                .WithFlag(8, out transmitEnable, name: "TXE - Transmit enable")
                .WithFlag(9, out receiveEnable, name: "RXE - Receive enable")
                .WithFlag(10, out dtrFlag, name: "DTR - Data transmit ready")
                .WithFlag(11, out rtsFlag, name: "RTS - Request to send")
                .WithFlag(12, out out1Flag, name: "OUT1")
                .WithFlag(13, out out2Flag, name: "OUT2")
                .WithFlag(14, out rtsEnable, name: "RTSEn - RTS hardware flow control enable")
                .WithFlag(15, out ctsEnable, name: "CTSEn - CTS hardware flow control enable")
                ;

            // The modem inputs have no pins except CTS and are low, which reads as 1.
            // Loopback connects them to the outputs, [HW Q14]
            Registers.Flag.Define(this)
                .WithFlag(0, FieldMode.Read, name: "CTS - Clear to send", valueProviderCallback: _ => CtsFlag())
                .WithFlag(1, FieldMode.Read, name: "DSR - Data set ready", valueProviderCallback: _ => !loopbackEnable.Value || dtrFlag.Value)
                .WithFlag(2, FieldMode.Read, name: "DCD - Data carrier detect", valueProviderCallback: _ => !loopbackEnable.Value || out1Flag.Value)
                .WithFlag(3, FieldMode.Read, name: "BUSY - UART busy", valueProviderCallback: _ => shiftActive || breakActive || txFifo.Count > 0)
                .WithFlag(4, FieldMode.Read, name: "RXFE - Receive FIFO empty", valueProviderCallback: _ => rxFifo.Count == 0)
                .WithFlag(5, FieldMode.Read, name: "TXFF - Transmit FIFO full", valueProviderCallback: _ => txFifo.Count >= FifoCapacity())
                .WithFlag(6, FieldMode.Read, name: "RXFF - Receive FIFO full", valueProviderCallback: _ => rxFifo.Count >= FifoCapacity())
                .WithFlag(7, FieldMode.Read, name: "TXFE - Transmit FIFO empty", valueProviderCallback: _ => txFifo.Count == 0)
                .WithFlag(8, FieldMode.Read, name: "RI - Ring indicator", valueProviderCallback: _ => !loopbackEnable.Value || out2Flag.Value)
                .WithReservedBits(9, 7)
                ;

            Registers.RawInterruptStatus.Define(this)
                .WithFlags(0, 11, FieldMode.Read, valueProviderCallback: (interrupt, _) => interruptRawStatuses[interrupt])
                .WithReservedBits(11, 5)
                ;

            Registers.LineControl.Define(this)
                .WithFlag(0, out breakFlag, name: "BRK - Send break")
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
                        lastRxEndNs = now;
                    }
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
                .WithFlag(0, out dmaRxEnable, name: "RXDMAE - Receive DMA enable")
                .WithFlag(1, out txdmae, name: "TXDMAE - Transmit DMA enable")
                .WithFlag(2, out dmaOnErr, name: "DMAONERR - DMA on error")
                .WithReservedBits(3, 13)
                ;

            Registers.InterruptFIFOLevel.Define(this, 0b010010)
                .WithValueField(0, 3, out transmitInterruptFifoLevelSelect, name: "TXIFLSEL - Transmit interrupt FIFO level select")
                .WithValueField(3, 3, out receiveInterruptFifoLevelSelect, name: "RXIFLSEL - Receive interrupt FIFO level select")
                .WithReservedBits(6, 10)
                ;

            Registers.InterruptClear.Define(this)
                .WithFlags(0, 11, FieldMode.Write, writeCallback: (interrupt, _, newValue) => { if (newValue) ClearInterrupt(interrupt); })
                .WithReservedBits(11, 5)
                ;

            Registers.ReceiveStatus.Define(this)
                .WithFlag(0, FieldMode.Read, name: "FE - Framing error", valueProviderCallback: _ => (rsrErrorFlags & FramingErrorFlag) != 0)
                .WithFlag(1, FieldMode.Read, name: "PE - Parity error", valueProviderCallback: _ => (rsrErrorFlags & ParityErrorFlag) != 0)
                .WithFlag(2, FieldMode.Read, name: "BE - Break error", valueProviderCallback: _ => (rsrErrorFlags & BreakErrorFlag) != 0)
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

        // The errors stay in RIS, only ICR clears them there, [HW Q7]
        private void ClearReceiveStatus()
        {
            rsrErrorFlags = 0;
            overrunSticky = false;
        }

        // A write of LCR_H applies the pending IBRD. FEN 1 -> 0 empties
        // both FIFOs. The write callback of FEN fires on every write of
        // LCR_H, also when FEN itself does not change.
        private void OnLineControlWritten(bool oldFen, bool newFen)
        {
            integerBaudRate = pendingIntegerBaudRate;
            if (!newFen && oldFen)
            {
                rxFifo.Clear();
                txFifo.Clear();
            }
        }

        private uint ReadDataRegister()
        {
            if (rxFifo.Count == 0)
            {
                lastReadErrorFlags = 0;
                return 0;
            }
            var entry = rxFifo.Dequeue();
            lastReadErrorFlags = entry >> 8;
            rsrErrorFlags = lastReadErrorFlags;
            UpdateLocked();
            return entry & 0xFF;
        }

        private void WriteDataRegister(uint value)
        {
            if (txFifo.Count >= FifoCapacity())
            {
                return; // a write to a full FIFO is ignored
            }
            ++transmitRequests;
            txFifo.Enqueue((byte)(value & WordMask()));
            // Before it moves to the shift register: without the FIFO this alone sets TXRIS, [HW Q4]
            UpdateLocked();
            StartTxLocked(now);
        }

        private uint InterruptMask => Renode.Utilities.BitHelper.GetValueFromBitsArray(interruptMasks);

        private uint MaskedInterruptStatus => RawInterruptStatus & InterruptMask;

        private uint RawInterruptStatus => Renode.Utilities.BitHelper.GetValueFromBitsArray(interruptRawStatuses);

        private IFlagRegisterField breakFlag;
        private IFlagRegisterField ctsEnable;
        private IFlagRegisterField dmaOnErr;
        private IFlagRegisterField dmaRxEnable;
        private IFlagRegisterField enableFifoBuffers;
        private IFlagRegisterField dtrFlag;
        private IFlagRegisterField evenParitySelect;
        private IFlagRegisterField out1Flag;
        private IFlagRegisterField out2Flag;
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
        private readonly Queue<byte> transmitted;
        private readonly Queue<PinEdge> txEdges;
        private readonly Queue<PinEdge> rxEdges;
        private readonly LimitTimer eventTimer;
        private readonly IMachine machine;
        private readonly RpGpioBase gpio;
        private readonly int id;
        private readonly IRPClocks clocks;

        private bool shiftActive;
        private byte shiftChar;
        private ulong txEndNs;
        private ulong lineFreeNs;
        private ulong lastRxEndNs;
        private ulong now;
        private ulong clkPeri;
        private ulong armedNs = ulong.MaxValue;
        private bool notifying;
        private bool wasAtRxTrigger;
        private bool wasAtTxTrigger = true;
        private int lastRxRequests;
        private int lastTxRequests;
        private bool breakActive;
        private bool breakLooped;
        private ulong breakStartNs;
        private ulong lineHighNs;
        private bool plannedTx = true;
        private bool drivenTx = true;
        private volatile bool hasTxEdges;
        private ulong edgeLimit;
        private ulong rxPins;
        private bool rxLevel = true;
        private volatile bool rxPinActive; // edges wait or a character has started
        private bool rxActive;
        private ulong rxStartNs;
        private double rxBitNs;
        private int rxBit;
        private uint rxShift;
        private bool rxStopHigh;
        private ulong lastRxEdgeNs;
        private bool mixedReceive;
        private bool mixedReceiveReported;
        private bool drivenRts = true;
        private volatile bool ctsHigh;
        private int ctsEdge;
        private uint rsrErrorFlags;
        private uint lastReadErrorFlags;
        private bool overrunSticky;
        private bool overrunNext;
        private bool rxRequestPending;
        private bool txRequestPending;
        private ulong receivedCharacters;
        private ulong transmitRequests;

        // Bits of RSR, in DR they are 8 places higher
        private const uint FramingErrorFlag = 1;
        private const uint ParityErrorFlag = 2;
        private const uint BreakErrorFlag = 4;
        private const uint OverrunErrorFlag = 8;
        private const uint InterruptsCount = 11;
        private const int TransmitRequestLine = 0;
        private const int ReceiveRequestLine = 1;

        // Time of the change that this thread is making
        [ThreadStatic]
        private static ulong levelChangeNs;

        private struct PinEdge
        {
            public PinEdge(ulong time, bool level)
            {
                Time = time;
                Level = level;
            }
            public ulong Time;
            public bool Level;
        }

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
