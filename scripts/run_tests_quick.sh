#!/bin/bash

# Quick smoke test script - runs only essential tests for faster feedback
# Usage: ./scripts/run_tests_quick.sh [OPTIONS]
#   --skip-build    Skip building the peripherals DLL and pico-examples

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
ARGS=("$@")
VENV_DIR="$REPO_DIR/venv"
VENV_PYTHON="$VENV_DIR/bin/python3"

SKIP_BUILD=0

# Parse arguments
while [[ $# -gt 0 ]]; do
    case $1 in
        --skip-build)
            SKIP_BUILD=1
            shift
            ;;
        -h|--help)
            echo "Usage: $0 [OPTIONS]"
            echo ""
            echo "Options:"
            echo "  --skip-build    Skip building the peripherals DLL and pico-examples"
            echo "  -h, --help      Show this help message"
            exit 0
            ;;
        *)
            echo "Unknown option: $1"
            exit 1
            ;;
    esac
done

# Only one script may use this checkout at a time, see repo_lock.py
if ! [ "${RENODE_RP2040_LOCK_HELD:-}" -ef "$REPO_DIR" ]; then
    exec python3 "$SCRIPT_DIR/repo_lock.py" -- "$BASH" "$SCRIPT_DIR/$(basename "${BASH_SOURCE[0]}")" "${ARGS[@]}"
fi
cd "$REPO_DIR"

# Check if virtual environment exists
if [ -d "$VENV_DIR" ] && [ -f "$VENV_PYTHON" ]; then
    source "$VENV_DIR/bin/activate"
    PYTHON_CMD="$VENV_PYTHON"
else
    PYTHON_CMD="python3"
fi

# Build unless skipped
if [ "$SKIP_BUILD" -eq 0 ]; then
    ./scripts/build_peripherals.sh
    ./scripts/build_pico_examples.sh
else
    echo "Skipping DLL and pico-examples build (--skip-build specified)"
fi

# Create output directory
OUTPUT_DIR="$REPO_DIR/output/integration"
mkdir -p "$OUTPUT_DIR"

# Run only essential smoke tests (representative subset)
# These tests cover: GPIO, UART, timer, multicore, DMA, PIO
SMOKE_TEST_LIST="$(mktemp)"
trap 'rm -f "$SMOKE_TEST_LIST"' EXIT
cat > "$SMOKE_TEST_LIST" << 'EOF'
- testcases/blink/blink.robot
- testcases/blink_simple/blink_simple.robot
- testcases/hello_world/serial/hello_serial.robot
- testcases/timer/hello_timer/hello_timer.robot
- testcases/divider/hello_divider/hello_divider.robot
- testcases/dma/hello_dma/hello_dma.robot
- testcases/multicore/hello_multicore/hello_multicore.robot
- testcases/pio/hello_pio/hello_pio.robot
EOF

echo "=========================================="
echo "Running SMOKE TESTS (8 essential tests)"
echo "=========================================="

$PYTHON_CMD -u ./scripts/run_tests.py -r 3 -f "$SMOKE_TEST_LIST" -o "$OUTPUT_DIR"
