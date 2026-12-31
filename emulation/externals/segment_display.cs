using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Utilities;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class SegmentDisplay : ISegmentDisplay, IGPIOReceiver
    {
        public SegmentDisplay(IMachine machine, int segments = 7, int cells = 1, int colon = 0, bool commonAnode = false)
        {
            sync = new object();
            NumberOfSegments = segments;
            NumberOfCells = cells;
            Colon = colon;
            CommonAnode = commonAnode;
            this.segments = new bool[NumberOfSegments];
            this.cells = new bool[NumberOfCells];
            this.machine = machine;
            Reset();
        }

        public void Reset()
        {
            for (int c = 0; c < NumberOfCells; ++c)
            {
                this.cells[c] = false;
            }

            for (int s = 0; s < NumberOfSegments; ++s)
            {
                this.segments[s] = false;
            }
        }

        public void OnGPIO(int number, bool value)
        {
            if (number >= NumberOfSegments + NumberOfCells)
            {
                return;
            }

            // if cells change 
            if (number < NumberOfCells)
            {
                SetCell(number, value);
            }
            else
            {
                SetSegment(number - NumberOfCells, value);
            }
        }

        /// <summary>
        /// Every change of an input, with the levels of cells and segments. How long a digit has to be driven to look lit
        /// is a matter of the observer: a multiplexed display changes many times before a digit is complete.
        /// </summary>
        public event Action<ISegmentDisplay, bool[], bool[]> StateChanged;

        public void SetSegment(int number, bool state)
        {
            bool stateChanged = false;

            lock (sync)
            {
                if (segments[number] != state)
                {
                    segments[number] = state;
                    stateChanged = true;
                }
            }

            if (stateChanged)
            {
                TriggerStateChange();
            }

        }

        public void SetCell(int number, bool state)
        {
            bool stateChanged = false;
            lock (sync)
            {
                if (cells[number] != state)
                {
                    cells[number] = state;
                    stateChanged = true;
                }
            }

            if (stateChanged)
            {
                TriggerStateChange();
            }
        }

        public bool[] Segments
        {
            get => segments;
        }

        public bool[] Cells
        {
            get => cells;
        }


        public readonly int NumberOfSegments;
        public readonly int NumberOfCells;
        public readonly int Colon;
        // Segments are lit by the low level, cells are enabled by the high one. Segments and Cells
        // are always levels of the pins
        public readonly bool CommonAnode;

        private void TriggerStateChange()
        {
            StateChanged?.Invoke(this, cells, segments);
        }

        private readonly object sync;
        private bool[] segments;
        private bool[] cells;
        private IMachine machine;
    }
}
