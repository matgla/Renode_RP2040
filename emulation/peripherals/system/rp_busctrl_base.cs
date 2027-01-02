/**
 * rp_busctrl_base.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Linq;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Logging.Profiling;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.DMA;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Bus priority and performance counters, measured on RP2350 with tests/hardware/sysblocks_questions (Q5, Q6, Q8). A chip gives
    // the offsets, its events and the ports of its address map.
    //
    // The priority is only stored, there is no contention in the simulation. ACK always reads 1, as on the chip.
    //
    // The counters count loads and stores of the cores and transfers of the DMA. Not counted: fetches of instructions, accesses of
    // the monitor, contested accesses and stalls of other ports than APB. A stall of APB is the time of a register that answers at
    // once: 2 cycles of a read and 3 of a write.
    //
    // An access of a core is seen by a hook of Renode, which makes the core many times slower. The hook is used only while a
    // counter needs it and CountCoreAccesses is true. It is the same one that "cpu0 EnableProfiling" uses, so they do not work together.
    public abstract class RpBusCtrlBase : RpSystemBlock, IDmaTransferObserver
    {
        protected RpBusCtrlBase(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpDma dma) : base(machine, address)
        {
            cpus = new[] { cpu0, cpu1 };
            this.dma = dma;
        }

        // Slows the cores down while it is true and a counter runs, so it is off by default. Without it only the DMA is counted.
        // $count_core_accesses of boards/initialize_board.resc sets it
        public bool CountCoreAccesses
        {
            get => countCoreAccesses;
            set
            {
                countCoreAccesses = value;
                UpdateCounting();
            }
        }

        public override void Reset()
        {
            base.Reset();
            lock (sync)
            {
                System.Array.Clear(counters, 0, counters.Length);
            }
            UpdateCounting();
        }

        public void OnTransfers(uint source, uint sourceStep, uint destination, uint destinationStep, uint count)
        {
            if (sourceStep == 0 && destinationStep == 0)
            {
                Count(GetPort(source, NoCore), false, count);
                Count(GetPort(destination, NoCore), true, count);
                return;
            }
            for (uint i = 0; i < count; ++i)
            {
                Count(GetPort(source + i * sourceStep, NoCore), false, 1);
                Count(GetPort(destination + i * destinationStep, NoCore), true, 1);
            }
        }

        protected void DefineRegisters(long counterOffset, int selectBits)
        {
            RegistersCollection.DefineRegister(0x0)
                .WithFlag(0, name: "PROC0")
                .WithReservedBits(1, 3)
                .WithFlag(4, name: "PROC1")
                .WithReservedBits(5, 3)
                .WithFlag(8, name: "DMA_R")
                .WithReservedBits(9, 3)
                .WithFlag(12, name: "DMA_W")
                .WithReservedBits(13, 19);
            RegistersCollection.DefineRegister(0x4, 1)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => true, name: "BUS_PRIORITY_ACK")
                .WithReservedBits(1, 31);
            for (var i = 0; i < CounterCount; ++i)
            {
                var index = i;
                RegistersCollection.DefineRegister(counterOffset + 8 * i)
                    .WithValueField(0, 32, name: "PERFCTR" + i,
                        valueProviderCallback: _ =>
                        {
                            UpdateDma();
                            lock (sync)
                            {
                                return counters[index];
                            }
                        },
                        writeCallback: (_, __) =>
                        {
                            UpdateDma();
                            lock (sync)
                            {
                                counters[index] = 0;
                            }
                        });
                // 0x1f is no event on RP2040 and accesses to SRAM6 on RP2350
                RegistersCollection.DefineRegister(counterOffset + 4 + 8 * i, 0x1f)
                    .WithValueField(0, selectBits, out selects[i], name: "PERFSEL" + i,
                        writeCallback: (_, __) =>
                        {
                            UpdateDma();
                            UpdateCounting();
                        })
                    .WithReservedBits(selectBits, 32 - selectBits);
            }
        }

        // Called after every change of what is counted
        protected void UpdateCounting()
        {
            uint ports = 0;
            lock (sync)
            {
                for (var i = 0; i < CounterCount; ++i)
                {
                    events[i] = Enabled ? GetEvent((uint)selects[i].Value) : default(BusEvent);
                    if (events[i].Kind != EventKind.None)
                    {
                        ports |= 1u << events[i].Port;
                    }
                }
                countedPorts = ports;
            }
            dma.TransferObserver = ports != 0 ? this : null;
            UpdateHooks(ports != 0 && countCoreAccesses);
            if (ports != 0 && !countCoreAccesses && !warned)
            {
                warned = true;
                this.Log(LogLevel.Warning, "A performance counter was selected, but it counts only the DMA. " +
                    "To count accesses of the cores, set CountCoreAccesses to true, which makes them slower");
            }
        }

        // Transfers that are due belong to the old selection
        protected void UpdateDma()
        {
            if (countedPorts != 0)
            {
                dma.Update();
            }
        }

        protected void Count(int port, bool write, uint count)
        {
            if (port < 0 || (countedPorts >> port & 1) == 0)
            {
                return;
            }
            lock (sync)
            {
                for (var i = 0; i < CounterCount; ++i)
                {
                    if (events[i].Port != port)
                    {
                        continue;
                    }
                    ulong weight = events[i].Kind == EventKind.Access ? 1u
                        : events[i].Kind == EventKind.Stall && port == ApbPort ? (write ? ApbWriteStall : ApbReadStall) : 0u;
                    counters[i] = (uint)System.Math.Min(counters[i] + weight * count, CounterMaximum);
                }
            }
        }

        // Accesses that the hook must not count, because the chip doesn't or the model counts them itself
        protected virtual bool IsIgnored(uint address) => false;

        protected abstract bool Enabled { get; }

        // core is NoCore for the DMA. Negative for an access that does not go through the crossbar
        protected abstract int GetPort(uint address, int core);

        protected abstract BusEvent GetEvent(uint select);

        protected abstract int ApbPort { get; }

        private void UpdateHooks(bool needed)
        {
            if (needed == hooked)
            {
                return;
            }
            hooked = needed;
            for (var i = 0; i < cpus.Length; ++i)
            {
                cpus[i].SetHookAtMemoryAccess(needed ? (i == 0 ? (MemoryAccessHook)OnAccessOfCore0 : OnAccessOfCore1) : null);
                // Blocks that are translated already do not call the hook
                cpus[i].RequestTranslationCacheClearing();
                if (needed)
                {
                    // The rest of the present block, too. The write that started the counters is done again, which changes nothing
                    cpus[i].RequestTranslationBlockRestart(quiet: true);
                }
            }
        }

        private void OnAccessOfCore0(ulong pc, MemoryOperation operation, ulong virtualAddress, ulong physicalAddress, uint width, ulong value)
        {
            OnCoreAccess(0, operation, (uint)physicalAddress, width);
        }

        private void OnAccessOfCore1(ulong pc, MemoryOperation operation, ulong virtualAddress, ulong physicalAddress, uint width, ulong value)
        {
            OnCoreAccess(1, operation, (uint)physicalAddress, width);
        }

        private void OnCoreAccess(int core, MemoryOperation operation, uint address, uint width)
        {
            if (operation == MemoryOperation.InsnFetch || IsIgnored(address))
            {
                return;
            }
            Count(GetPort(address, core), operation == MemoryOperation.MemoryWrite || operation == MemoryOperation.MemoryIOWrite,
                width > 4 ? 2u : 1u);
        }

        private bool hooked;
        private bool countCoreAccesses;
        private bool warned;
        private volatile uint countedPorts;
        private readonly CortexM[] cpus;
        private readonly RpDma dma;
        private readonly uint[] counters = new uint[CounterCount];
        private readonly BusEvent[] events = new BusEvent[CounterCount];
        private readonly IValueRegisterField[] selects = new IValueRegisterField[CounterCount];
        private readonly object sync = new object();

        protected const int NoCore = -1;
        private const int CounterCount = 4;
        private const uint CounterMaximum = 0xffffff;
        private const uint ApbReadStall = 2;
        private const uint ApbWriteStall = 3;

        protected enum EventKind
        {
            None,
            Access,
            Stall
        }

        protected struct BusEvent
        {
            public int Port;
            public EventKind Kind;
        }
    }
}
