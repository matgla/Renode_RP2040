# Continuous integration

Workflows are in `.github/workflows`. Linux jobs run in one image, macOS and Windows jobs install Renode on the runner.

| Workflow | What it runs |
| :--- | :--- |
| `unit_tests.yml` | C# and Renode unit tests on Linux |
| `integration_tests.yml` | builds `Peripherals.dll`, then integration tests on Linux and Windows, the PIO benchmark, and on `main` also macOS |
| `ci_image.yml` | gives the image to both, and builds it when it does not exist |

## The image

`ci/Dockerfile` has everything that the Linux jobs need: Ubuntu 26.04, .NET SDK 10, Renode, the Python packages of `tests/requirements.txt` and `pico-examples` built for both chips (only the `.elf` and `.bin` files, in `/opt/pico-examples`). The Arm compiler is used only while the image is built.

It is stored as `ghcr.io/matgla/renode_rp2040-ci:<tag>`. The tag is a hash of its inputs, printed by `ci/image_tag.sh`: the Dockerfile, `tests/requirements.txt`, `tests/pico_examples_revision`, the patches and the scripts that build the examples. So:

- a change of these files builds a new image in the same pull request, other changes use the existing one
- a new file copied by the Dockerfile has to be added to `ci/image_tag.sh` and `ci/Dockerfile.dockerignore`
- a new version of Renode is changed in `ci/Dockerfile` (`RENODE_VERSION` and `RENODE_SHA256`), and in the macOS and Windows workflows
- the image does not change on its own. To get newer system packages, change anything in the Dockerfile

A pull request from a fork can use the image, but can't push a new one. When it changes the inputs, a maintainer has to push its branch to this repository first.

## The same environment locally

```bash
./ci/build_image.sh                # podman or docker
podman run --rm -it --security-opt label=disable -v "$PWD:/work" -w /work renode_rp2040-ci:latest

# Inside, in a checkout without its own tests/pico-examples
ln -s "$PICO_EXAMPLES" tests/pico-examples
dotnet build emulation/Peripherals.csproj -c Release
python3 scripts/run_unit_tests.py
python3 scripts/run_tests.py -r 3 -f tests/tests.yaml
```
