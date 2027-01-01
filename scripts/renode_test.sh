#!/usr/bin/env bash
#
# renode_test.sh
#
# Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#
# renode-test with its results (log.html, report.html, robot_output.xml, logs, snapshots) in output/renode-test
# instead of the current directory. renode-test on Linux/macOS appends "-r $(pwd)", so it runs from there.
# Temporary files of Renode go to tmp/renode, see renode_temp.py.
# Usage: ./scripts/renode_test.sh tests/unit/sio/sio_rp2350_unit_tests.robot -f "*Doorbell*"

set -e

REPO_DIR="$(cd "$(dirname "$0")/.." && pwd)"
RESULTS_DIR="${RENODE_TEST_RESULTS_DIR:-$REPO_DIR/output/renode-test}"
RENODE_TEST="${RENODE_TEST:-renode-test}"

ARGS=()
for arg in "$@"; do
    if [ -e "$arg" ]; then
        ARGS+=("$(realpath "$arg")")
    else
        ARGS+=("$arg")
    fi
done

mkdir -p "$RESULTS_DIR"
cd "$RESULTS_DIR"
exec python3 "$REPO_DIR/scripts/renode_temp.py" "$RENODE_TEST" "${ARGS[@]}"
