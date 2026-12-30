#!/bin/bash

# Setup script for creating and configuring Python virtual environment
# for running Renode RP2040 tests

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"

# Only one script may use this checkout at a time, see repo_lock.py
if ! [ "${RENODE_RP2040_LOCK_HELD:-}" -ef "$REPO_DIR" ]; then
    exec python3 "$SCRIPT_DIR/repo_lock.py" -- "$BASH" "$SCRIPT_DIR/$(basename "${BASH_SOURCE[0]}")" "$@"
fi
cd "$REPO_DIR"
VENV_DIR="$REPO_DIR/venv"

echo "Setting up virtual environment for Renode RP2040 tests..."

# Create virtual environment if it doesn't exist
if [ ! -d "$VENV_DIR" ]; then
    echo "Creating virtual environment at $VENV_DIR..."
    python3 -m venv "$VENV_DIR"
fi

# Activate virtual environment
echo "Activating virtual environment..."
source "$VENV_DIR/bin/activate"

# Upgrade pip
echo "Upgrading pip..."
pip install --upgrade pip

# Install requirements
echo "Installing test requirements..."
pip install -r "$REPO_DIR/tests/requirements.txt"

echo ""
echo "Virtual environment setup complete!"
echo ""
echo "To activate the virtual environment manually, run:"
echo "  source venv/bin/activate"
echo ""
echo "To run tests, use:"
echo "  ./scripts/run_tests.sh"
