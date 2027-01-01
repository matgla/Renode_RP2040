#!/bin/bash

# Run a single test or tests matching a pattern
# Usage: ./scripts/run_single_test.sh <test_name_or_pattern> [--skip-build] [--board rp2040|rp2350|all]
# Examples:
#   ./scripts/run_single_test.sh blink
#   ./scripts/run_single_test.sh dma
#   ./scripts/run_single_test.sh blink --skip-build
#   ./scripts/run_single_test.sh blink --board rp2350

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
ARGS=("$@")
VENV_DIR="$REPO_DIR/venv"
VENV_PYTHON="$VENV_DIR/bin/python3"

if [ $# -lt 1 ]; then
    echo "Usage: $0 <test_name_or_pattern> [--skip-build] [--board rp2040|rp2350|all]"
    echo ""
    echo "Examples:"
    echo "  $0 blink              # Run tests matching 'blink'"
    echo "  $0 hello_dma          # Run specific test"
    echo "  $0 dma --skip-build   # Run DMA tests, skip build"
    echo "  $0 blink --board rp2350  # Run RP2350 tests matching 'blink'"
    exit 1
fi

PATTERN="$1"
SKIP_BUILD=0
BOARD="all"

shift
while [[ $# -gt 0 ]]; do
    case $1 in
        --skip-build)
            SKIP_BUILD=1
            shift
            ;;
        -b|--board)
            BOARD="$2"
            shift 2
            ;;
        *)
            echo "Unknown option: $1"
            exit 1
            ;;
    esac
done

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
    for example_board in "${EXAMPLE_BOARDS[@]}"; do
        ./scripts/build_pico_examples.sh "$example_board"
    done
else
    echo "Skipping DLL and pico-examples build (--skip-build specified)"
fi

# Find matching tests
OUTPUT_DIR="$REPO_DIR/output/integration"
mkdir -p "$OUTPUT_DIR"

# Search for matching tests
echo "Searching for tests matching: $PATTERN"
MATCHING_TESTS=$(grep -hi "^- .*${PATTERN}.*\.robot$" "${TEST_LISTS[@]}" || true)

if [ -z "$MATCHING_TESTS" ]; then
    # Try searching in test file paths, RP2350 tests live in testcases/rp2350
    MATCHING_TESTS=$(find tests/testcases -name "*.robot" | grep -i "$PATTERN" | sed 's|^tests/||' || true)
    case "$BOARD" in
        rp2040) MATCHING_TESTS=$(printf '%s\n' "$MATCHING_TESTS" | grep -v "^testcases/rp2350/" || true) ;;
        rp2350) MATCHING_TESTS=$(printf '%s\n' "$MATCHING_TESTS" | grep "^testcases/rp2350/" || true) ;;
    esac
    MATCHING_TESTS=$(printf '%s\n' "$MATCHING_TESTS" | sed '/^$/d' | sed 's|^|- |')
fi

if [ -z "$MATCHING_TESTS" ]; then
    echo "No tests found matching: $PATTERN"
    exit 1
fi

# Create temporary test list
TEMP_TEST_LIST=$(mktemp)
trap 'rm -f "$TEMP_TEST_LIST"' EXIT

printf '%s\n' "$MATCHING_TESTS" > "$TEMP_TEST_LIST"
NUM_TESTS=$(wc -l < "$TEMP_TEST_LIST")
echo "Found $NUM_TESTS matching test(s):"
echo "$MATCHING_TESTS"
echo ""

$PYTHON_CMD -u ./scripts/run_tests.py -r 1 -f "$TEMP_TEST_LIST" -o "$OUTPUT_DIR" -j 1
