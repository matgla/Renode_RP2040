# Image of the Linux CI jobs: .NET SDK, Renode, Python packages of the tests and built pico-examples.
# Build it from the root of the repository with ci/build_image.sh, see docs/ci.md.
#
# The tag is a hash of the files listed in ci/image_tag.sh. A file copied here has to be on that list.

ARG UBUNTU=resolute

FROM ubuntu:${UBUNTU} AS examples
RUN apt-get update && apt-get install -y --no-install-recommends \
        binutils-arm-none-eabi \
        build-essential \
        ca-certificates \
        cmake \
        gcc-arm-none-eabi \
        git \
        libnewlib-arm-none-eabi \
        libstdc++-arm-none-eabi-newlib \
        ninja-build \
        python3 \
    && rm -rf /var/lib/apt/lists/*
# `git am` of the patches needs an identity
ENV GIT_AUTHOR_NAME=ci GIT_AUTHOR_EMAIL=ci@localhost \
    GIT_COMMITTER_NAME=ci GIT_COMMITTER_EMAIL=ci@localhost
WORKDIR /src
COPY scripts/build_pico_examples.sh scripts/repo_lock.py scripts/
COPY tests/pico_examples_revision tests/
COPY tests/pico_examples_patches/ tests/pico_examples_patches/
# Tests load only .elf and .bin files, the rest of the build takes over 2 GB
RUN ./scripts/build_pico_examples.sh \
    && ./scripts/build_pico_examples.sh pico2 \
    && mkdir /opt/pico-examples \
    && cd tests/pico-examples \
    && find build build_pico2 \( -name '*.elf' -o -name '*.bin' \) -not -path '*/_deps/*' -not -path '*/CMakeFiles/*' \
        -exec cp --parents -t /opt/pico-examples {} + \
    && rm -rf /src/tests/pico-examples /src/tmp

FROM mcr.microsoft.com/dotnet/sdk:10.0-${UBUNTU}
RUN apt-get update && apt-get install -y --no-install-recommends \
        procps \
        python3 \
        python3-pip \
    && rm -rf /var/lib/apt/lists/*

ARG RENODE_VERSION=1.17.1
ARG RENODE_SHA256=ac94177678f0ad8f76f0a95bb1b8ad666b448d9a71545b1a06c80b3a847f8d9c
RUN curl -fsSL -o /tmp/renode.tar.gz \
        "https://github.com/renode/renode/releases/download/v${RENODE_VERSION}/renode-${RENODE_VERSION}.linux-portable.tar.gz" \
    && echo "${RENODE_SHA256}  /tmp/renode.tar.gz" | sha256sum -c - \
    && mkdir /opt/renode \
    && tar -xzf /tmp/renode.tar.gz -C /opt/renode --strip-components=1 --no-same-owner \
    && rm /tmp/renode.tar.gz

# PYTHONPATH is also how IronPython in Renode finds these packages
COPY tests/requirements.txt /tmp/requirements.txt
RUN pip3 install --no-cache-dir --target /opt/python-packages -r /tmp/requirements.txt \
    && rm /tmp/requirements.txt

COPY --from=examples /opt/pico-examples /opt/pico-examples

# The checkout belongs to the user of the runner, the jobs run as root
RUN git config --system --add safe.directory '*'

ENV PATH=/opt/renode:/opt/renode/tests:$PATH \
    PYTHONPATH=/opt/python-packages \
    RenodePath=/opt/renode \
    PICO_EXAMPLES=/opt/pico-examples
