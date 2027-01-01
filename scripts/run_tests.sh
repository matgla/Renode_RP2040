#!/bin/bash

# Script to run Renode RP2040/RP2350 tests
# Uses virtual environment if available, otherwise falls back to system Python

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
ARGS=("$@")
VENV_DIR="$REPO_DIR/venv"
VENV_PYTHON="$VENV_DIR/bin/python3"

# Default values
SKIP_BUILD=0
JOBS=""
BOARD="all"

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

# Only one script may use this checkout at a time, see repo_lock.py
if ! [ "${RENODE_RP2040_LOCK_HELD:-}" -ef "$REPO_DIR" ]; then
    exec python3 "$SCRIPT_DIR/repo_lock.py" -- "$BASH" "$SCRIPT_DIR/$(basename "${BASH_SOURCE[0]}")" "${ARGS[@]}"
fi
cd "$REPO_DIR"

echo "Testing board(s): $BOARD"

# Check if virtual environment exists and activate it
if [ -d "$VENV_DIR" ] && [ -f "$VENV_PYTHON" ]; then
    echo "Using virtual environment at $VENV_DIR"
    source "$VENV_DIR/bin/activate"
    PYTHON_CMD="$VENV_PYTHON"
else
    echo "Warning: Virtual environment not found at $VENV_DIR"
    echo "Using system Python. For better isolation, run ./scripts/setup_venv.sh first"
    echo ""
    PYTHON_CMD="python3"
fi

# Build pico-examples unless skipped
if [ "$SKIP_BUILD" -eq 0 ]; then
    ./scripts/build_peripherals.sh
    for example_board in "${EXAMPLE_BOARDS[@]}"; do
        ./scripts/build_pico_examples.sh "$example_board"
    done
else
    echo "Skipping DLL and pico-examples build (--skip-build specified)"
fi

# Create output directory for test results
OUTPUT_DIR="$REPO_DIR/output/integration"
mkdir -p "$OUTPUT_DIR"
echo "Test output will be stored in: $OUTPUT_DIR"

# Build Python arguments
PYTHON_ARGS=(-u ./scripts/run_tests.py -r 3 -o "$OUTPUT_DIR")
for test_list in "${TEST_LISTS[@]}"; do
    PYTHON_ARGS+=(-f "$test_list")
done

# Add jobs argument if specified
if [ -n "$JOBS" ]; then
    PYTHON_ARGS+=(-j "$JOBS")
fi

# exec, so that signals reach run_tests.py, which stops the tests it started
exec "$PYTHON_CMD" "${PYTHON_ARGS[@]}"
