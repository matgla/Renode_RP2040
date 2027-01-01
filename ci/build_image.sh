#!/bin/bash

# Build the CI image locally with podman or docker
# Usage: ./ci/build_image.sh

set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

ENGINE="${CONTAINER_ENGINE:-$(command -v podman || command -v docker)}"
IMAGE="renode_rp2040-ci:$(./ci/image_tag.sh)"

"$ENGINE" build -f ci/Dockerfile -t "$IMAGE" -t renode_rp2040-ci:latest .
echo "Built $IMAGE"
