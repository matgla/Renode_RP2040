#!/bin/bash

# Print the tag of the CI image: a hash of everything that ci/Dockerfile copies, and of the Dockerfile itself

set -euo pipefail
# The order of the patches must not depend on the locale
export LC_ALL=C

cd "$(dirname "${BASH_SOURCE[0]}")/.."

{
    printf '%s\n' \
        ci/Dockerfile \
        scripts/build_pico_examples.sh \
        scripts/repo_lock.py \
        tests/pico_examples_revision \
        tests/requirements.txt
    printf '%s\n' tests/pico_examples_patches/*
} | xargs -d '\n' sha256sum | sha256sum | cut -c1-16
