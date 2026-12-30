#!/bin/bash

# Script to run Renode RP2040/RP2350 tests
# Uses virtual environment if available, otherwise falls back to system Python

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VENV_DIR="$SCRIPT_DIR/venv"
VENV_PYTHON="$VENV_DIR/bin/python3"

# Default values
SKIP_BUILD=0
JOBS=""
BOARD="all"

# Cleanup function to kill lingering dotnet processes
cleanup() {
    local exit_code=$?
    echo ""
    echo "Cleaning up lingering processes..."

    # Find and kill dotnet processes started by this script's tests
    # We use pgrep to find dotnet processes and check if they're related to renode
    if command -v pkill &> /dev/null; then
        # Kill dotnet processes that match renode patterns
        pkill -f "dotnet.*renode" 2>/dev/null || true
        pkill -f "renode.*dotnet" 2>/dev/null || true
        # Also kill any dotnet processes that may be test-related
        pkill -f "dotnet.*RobotFramework" 2>/dev/null || true
    fi

    # Additional cleanup using ps and grep for more targeted killing
    if command -v ps &> /dev/null; then
        # Get dotnet process IDs and kill them
        ps aux | grep -E "dotnet.*renode|renode.*dotnet" | grep -v grep | awk '{print $2}' | while read pid; do
            if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
                echo "Killing lingering dotnet process: $pid"
                kill -TERM "$pid" 2>/dev/null || true
                sleep 0.5
                kill -KILL "$pid" 2>/dev/null || true
            fi
        done 2>/dev/null || true
    fi

    echo "Cleanup complete."
    exit $exit_code
}

# Set trap to ensure cleanup runs on script exit (normal or error)
trap cleanup EXIT INT TERM

# Parse arguments
while [[ $# -gt 0 ]]; do
    case $1 in
        --skip-build)
            SKIP_BUILD=1
            shift
            ;;
        -j|--jobs)
            JOBS="$2"
            shift 2
            ;;
        -b|--board)
            BOARD="$2"
            shift 2
            ;;
        -h|--help)
            echo "Usage: $0 [OPTIONS]"
            echo ""
            echo "Options:"
            echo "  --skip-build    Skip building the peripherals DLL and pico-examples"
            echo "  -j, --jobs N    Number of parallel test jobs (default: auto = physical CPU cores)"
            echo "  -b, --board B   Board to test: rp2040, rp2350 or all (default: all)"
            echo "  -h, --help      Show this help message"
            exit 0
            ;;
        *)
            echo "Unknown option: $1"
            echo "Use -h or --help for usage information"
            exit 1
            ;;
    esac
done

# Test lists and pico-examples boards for selected chips
TEST_LISTS=()
EXAMPLE_BOARDS=()
case "$BOARD" in
    rp2040)
        TEST_LISTS=(tests/tests.yaml)
        EXAMPLE_BOARDS=(pico)
        ;;
    rp2350)
        TEST_LISTS=(tests/tests_rp2350.yaml)
        EXAMPLE_BOARDS=(pico2)
        ;;
    all)
        TEST_LISTS=(tests/tests.yaml tests/tests_rp2350.yaml)
        EXAMPLE_BOARDS=(pico pico2)
        ;;
    *)
        echo "Unknown board: $BOARD (expected rp2040, rp2350 or all)"
        exit 1
        ;;
esac
echo "Testing board(s): $BOARD"

# Check if virtual environment exists and activate it
if [ -d "$VENV_DIR" ] && [ -f "$VENV_PYTHON" ]; then
    echo "Using virtual environment at $VENV_DIR"
    source "$VENV_DIR/bin/activate"
    PYTHON_CMD="$VENV_PYTHON"
else
    echo "Warning: Virtual environment not found at $VENV_DIR"
    echo "Using system Python. For better isolation, run ./setup_venv.sh first"
    echo ""
    PYTHON_CMD="python3"
fi

# Build pico-examples unless skipped
if [ "$SKIP_BUILD" -eq 0 ]; then
    echo "Building RP2040 peripherals DLL"
    # Derive RenodePath from the renode on PATH unless set explicitly.
    # Portable packages keep assemblies next to the launcher, others in bin/.
    if [ -z "${RenodePath:-}" ] && command -v renode &> /dev/null; then
        RENODE_DIR="$(dirname "$(readlink -f "$(command -v renode)")")"
        if [ -f "$RENODE_DIR/bin/Infrastructure.dll" ]; then
            export RenodePath="$RENODE_DIR/bin"
        else
            export RenodePath="$RENODE_DIR"
        fi
        echo "Using RenodePath=$RenodePath"
    fi
    dotnet build ./emulation/Peripherals.csproj -c Release
    for example_board in "${EXAMPLE_BOARDS[@]}"; do
        ./tests/build_pico_examples.sh "$example_board"
    done
else
    echo "Skipping DLL and pico-examples build (--skip-build specified)"
fi

# Create output directory for test results
OUTPUT_DIR="${SCRIPT_DIR}/output"
mkdir -p "$OUTPUT_DIR"
echo "Test output will be stored in: $OUTPUT_DIR"

# Build Python arguments
PYTHON_ARGS="-u ./tests/run_tests.py -r 3 -o \"$OUTPUT_DIR\""
for test_list in "${TEST_LISTS[@]}"; do
    PYTHON_ARGS="$PYTHON_ARGS -f $test_list"
done

# Add jobs argument if specified
if [ -n "$JOBS" ]; then
    PYTHON_ARGS="$PYTHON_ARGS -j $JOBS"
fi

eval $PYTHON_CMD $PYTHON_ARGS