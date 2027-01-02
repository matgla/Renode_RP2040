#!/usr/bin/env python3
"""
I2C Peripheral Unit Test Runner

Cross-platform test runner for I2C peripheral unit tests.
Supports Windows, Linux, and macOS.

Usage:
    python scripts/run_unit_tests.py [options]

Options:
    -c, --cs-only       Run only C# unit tests
    -r, --renode-only   Run only Renode Python tests
    -v, --verbose       Enable verbose output
    -o, --output DIR    Output directory for test results
    -e, --renode-test   Path to renode-test executable
    -h, --help          Show this help message

Examples:
    python scripts/run_unit_tests.py                    # Run all tests
    python scripts/run_unit_tests.py -c                 # Run only C# tests
    python scripts/run_unit_tests.py -r -v              # Run only Renode tests with verbose output
    python scripts/run_unit_tests.py -e /path/to/renode-test
"""

import os
import sys
import subprocess
import argparse
import platform
import shutil
from pathlib import Path
from datetime import datetime
from typing import List, Tuple, Optional
from xml.etree import ElementTree

import renode_temp
import repo_lock


class Colors:
    """ANSI color codes for terminal output."""
    RED = '\033[0;31m'
    GREEN = '\033[0;32m'
    YELLOW = '\033[1;33m'
    BLUE = '\033[0;34m'
    CYAN = '\033[0;36m'
    NC = '\033[0m'  # No Color
    BOLD = '\033[1m'

    @classmethod
    def disable(cls):
        """Disable colors (for Windows or non-terminal output)."""
        cls.RED = ''
        cls.GREEN = ''
        cls.YELLOW = ''
        cls.BLUE = ''
        cls.CYAN = ''
        cls.NC = ''
        cls.BOLD = ''


class TestRunner:
    """Main test runner class."""
    
    def __init__(self, args: argparse.Namespace):
        self.args = args
        self.repo_dir = Path(__file__).resolve().parent.parent
        self.output_dir = Path(args.output) if args.output else self.repo_dir / "output" / "unit"
        self.passed = 0
        self.failed = 0
        self.skipped = 0
        
        # Ensure output directory exists
        self.output_dir.mkdir(parents=True, exist_ok=True)
        
        # Detect platform
        self.is_windows = platform.system() == "Windows"
        self.is_linux = platform.system() == "Linux"
        self.is_macos = platform.system() == "Darwin"
        
        # Disable colors on Windows if not supported
        if self.is_windows and not os.environ.get('ANSICON'):
            Colors.disable()
    
    def log(self, message: str, color: str = Colors.NC, bold: bool = False):
        """Print a colored message."""
        prefix = Colors.BOLD if bold else ""
        print(f"{prefix}{color}{message}{Colors.NC}")
    
    def log_section(self, title: str):
        """Print a section header."""
        print()
        self.log("=" * 60, Colors.CYAN)
        self.log(title, Colors.CYAN, bold=True)
        self.log("=" * 60, Colors.CYAN)
        print()
    
    def run_command(
        self, 
        cmd: List[str], 
        description: str, 
        timeout: int = 300,
        cwd: Optional[Path] = None,
        env: Optional[dict] = None
    ) -> Tuple[bool, str]:
        """Run a command and return success status and output."""
        if self.args.verbose:
            self.log(f"Running: {' '.join(cmd)}", Colors.BLUE)
        
        try:
            result = subprocess.run(
                cmd,
                capture_output=True,
                text=True,
                timeout=timeout,
                cwd=cwd or self.repo_dir,
                env=env
            )
            
            output = result.stdout + result.stderr
            
            if result.returncode == 0:
                return True, output
            else:
                return False, output
                
        except subprocess.TimeoutExpired as e:
            # The output shows which test was running. It is in bytes, also with text=True
            output = "".join(part.decode("utf-8", "replace") if isinstance(part, bytes) else part
                             for part in (e.stdout, e.stderr) if part)
            return False, f"{output}\nCommand timed out after {timeout} seconds"
        except Exception as e:
            return False, f"Error running command: {e}"
    
    def find_renode_test(self) -> Optional[str]:
        """Find the renode-test executable."""
        if self.args.renode_test:
            return shutil.which(self.args.renode_test)
        
        # Try common names/paths
        names = ["renode-test", "renode-test.exe"]
        for name in names:
            path = shutil.which(name)
            if path:
                return path
        
        # Try common installation paths on Windows
        if self.is_windows:
            common_paths = [
                Path("C:/Program Files/Renode/bin/renode-test.exe"),
                Path("C:/Renode/bin/renode-test.exe"),
                Path(os.environ.get("LOCALAPPDATA", "")) / "Renode" / "bin" / "renode-test.exe",
            ]
            for path in common_paths:
                if path.exists():
                    return str(path)
        
        return None
    
    def find_dotnet(self) -> Optional[str]:
        """Find the dotnet executable."""
        return shutil.which("dotnet")
    
    def find_renode_path(self) -> Optional[str]:
        """Find the directory with Renode assemblies, which the C# projects reference."""
        if os.environ.get("RenodePath"):
            return os.environ["RenodePath"]
        
        renode_test = self.find_renode_test()
        if renode_test:
            # Portable packages keep assemblies next to the launcher, others in bin/
            renode_dir = Path(renode_test).resolve().parent
            for path in (renode_dir, renode_dir / "bin"):
                if (path / "Infrastructure.dll").exists():
                    return str(path)
        
        return None
    
    def run_cs_tests(self) -> bool:
        """Run C# unit tests using dotnet test."""
        self.log_section("C# Unit Tests")
        
        dotnet = self.find_dotnet()
        if not dotnet:
            self.log("ERROR: dotnet not found in PATH", Colors.RED)
            self.log("Please install .NET SDK from https://dotnet.microsoft.com/download", Colors.YELLOW)
            return False
        
        self.log(f"Using dotnet: {dotnet}")
        
        # Counts are read from the trx report, as the console output is localized
        report = self.output_dir.resolve() / "cs_test.trx"
        report.unlink(missing_ok=True)
        
        test_cmd = [
            dotnet,
            "test",
            "Peripherals.Tests.csproj",
            "-c", "Release",
            "--logger", f"trx;LogFileName={report}",
            "--logger", "console;verbosity=normal"
        ]
        
        renode_path = self.find_renode_path()
        if renode_path:
            self.log(f"Using Renode assemblies: {renode_path}")
            test_cmd.append(f"-p:RenodePath={renode_path}")
        
        self.log("Building and running C# unit tests...", Colors.BLUE)
        success, output = self.run_command(
            test_cmd,
            "Running C# unit tests",
            cwd=self.repo_dir / "emulation"
        )
        
        (self.output_dir / "cs_test.log").write_text(output, encoding="utf-8")
        
        passed, failed = self.read_test_report(report)
        self.passed += passed
        self.failed += failed
        
        if passed + failed == 0:
            # dotnet test returns success when it discovers no tests
            self.log("ERROR: no C# tests were run (build failure or no tests found)", Colors.RED)
            success = False
        
        if success:
            self.log(f"C# tests passed ({passed})", Colors.GREEN)
        else:
            self.log("C# tests failed", Colors.RED)
        
        if self.args.verbose or not success:
            print(output)
        
        return success
    
    def read_test_report(self, report: Path) -> Tuple[int, int]:
        """Return numbers of passed and failed tests from a trx report."""
        if not report.exists():
            return 0, 0
        
        counters = ElementTree.parse(report).getroot().find(".//{*}Counters")
        if counters is None:
            return 0, 0
        
        passed = int(counters.get("passed", 0))
        return passed, int(counters.get("executed", 0)) - passed
    
    def run_renode_tests(self) -> bool:
        """Run Renode Python tests."""
        self.log_section("Renode Python Tests")
        
        renode_test = self.find_renode_test()
        if not renode_test:
            self.log("WARNING: renode-test not found, skipping Renode tests", Colors.YELLOW)
            self.log("Install Renode from https://renode.io/ or use -e to specify path", Colors.YELLOW)
            self.skipped += 1
            return True  # Don't fail if renode is not installed
        
        self.log(f"Using renode-test: {renode_test}")
        
        # Collect every Renode unit test suite (tests/unit/<peripheral>/*.robot)
        robot_files = sorted((self.repo_dir / "tests" / "unit").glob("*/*.robot"))
        
        if not robot_files:
            self.log("ERROR: No Renode unit test suites found in tests/unit", Colors.RED)
            return False
        
        return self.run_robot_files(renode_test, robot_files, "Renode", "renode_test.log")
    
    def run_robot_files(self, renode_test: str, robot_files: list, name: str, log_name: str, options: list = []) -> bool:
        """Run Renode unit test suites."""
        self.log(f"Running {name} tests...", Colors.BLUE)
        test_cmd = [renode_test] + [str(f) for f in robot_files] + options
        
        if self.args.verbose:
            test_cmd.append("--verbose")
        
        # renode-test on Linux/macOS writes its results to the current directory ("-r $(pwd)" after our arguments)
        results_dir = self.output_dir.resolve() / "renode"
        results_dir.mkdir(parents=True, exist_ok=True)
        test_cmd += ["-r", str(results_dir)]
        test_log = self.output_dir / log_name
        success, output = self.run_command(
            test_cmd,
            f"Running {name} tests",
            timeout=900,  # only against a hang: 3-6 minutes in CI, depends on the speed of the runner
            cwd=results_dir,
            env=renode_temp.environment()
        )
        
        test_log.write_text(output, encoding="utf-8")
        
        # Parse results
        if success:
            self.passed += 1
            self.log(f"{name} tests passed", Colors.GREEN)
        else:
            self.failed += 1
            self.log(f"{name} tests failed", Colors.RED)
        
        if self.args.verbose or not success:
            print(output)
        
        return success
    
    def print_summary(self, start_time: datetime, success: bool) -> int:
        """Print test summary and return the exit code."""
        elapsed = (datetime.now() - start_time).total_seconds()
        
        self.log_section("Test Summary")
        
        self.log(f"Total time: {elapsed:.2f} seconds")
        self.log(f"Tests passed: {self.passed}", Colors.GREEN if self.passed > 0 else Colors.NC)
        self.log(f"Tests failed: {self.failed}", Colors.RED if self.failed > 0 else Colors.NC)
        if self.skipped > 0:
            self.log(f"Tests skipped: {self.skipped}", Colors.YELLOW)
        
        print()
        self.log(f"Output directory: {self.output_dir}", Colors.CYAN)
        
        # List log files
        log_files = list(self.output_dir.glob("*.log"))
        if log_files:
            self.log("Log files:", Colors.CYAN)
            for log_file in log_files:
                print(f"  - {log_file.name}")
        
        print()
        
        if self.failed > 0 or not success:
            self.log("SOME TESTS FAILED", Colors.RED, bold=True)
            return 1
        elif self.passed > 0:
            self.log("ALL TESTS PASSED", Colors.GREEN, bold=True)
            return 0
        else:
            self.log("NO TESTS WERE RUN", Colors.YELLOW, bold=True)
            return 1
    
    def run(self) -> int:
        """Run all requested tests."""
        start_time = datetime.now()
        
        self.log("=" * 60, Colors.CYAN)
        self.log("Peripheral Unit Test Runner", Colors.CYAN, bold=True)
        self.log(f"Platform: {platform.system()} ({platform.machine()})", Colors.CYAN)
        self.log(f"Output: {self.output_dir}", Colors.CYAN)
        self.log("=" * 60, Colors.CYAN)
        
        success = True
        
        # Run C# tests
        if not self.args.renode_only:
            if not self.run_cs_tests():
                success = False
        
        # Run Renode tests
        if not self.args.cs_only:
            if not self.run_renode_tests():
                success = False
        
        # Print summary
        return self.print_summary(start_time, success)


def create_argument_parser() -> argparse.ArgumentParser:
    """Create the argument parser."""
    parser = argparse.ArgumentParser(
        description="I2C Peripheral Unit Test Runner",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="""
Examples:
  python scripts/run_unit_tests.py                    # Run all tests
  python scripts/run_unit_tests.py -c                 # Run only C# tests
  python scripts/run_unit_tests.py -r -v              # Run only Renode tests, verbose
  python scripts/run_unit_tests.py -e /path/to/renode-test  # Specify renode-test path
        """
    )
    
    parser.add_argument(
        "-c", "--cs-only",
        action="store_true",
        help="Run only C# unit tests"
    )
    
    parser.add_argument(
        "-r", "--renode-only",
        action="store_true",
        help="Run only Renode Python tests"
    )
    
    parser.add_argument(
        "-v", "--verbose",
        action="store_true",
        help="Enable verbose output"
    )
    
    parser.add_argument(
        "-o", "--output",
        metavar="DIR",
        help="Output directory for test results (default: output/unit)"
    )
    
    parser.add_argument(
        "-e", "--renode-test",
        metavar="PATH",
        help="Path to renode-test executable"
    )
    
    return parser


def main():
    """Main entry point."""
    parser = create_argument_parser()
    args = parser.parse_args()
    
    repo_lock.acquire(" ".join(sys.argv))
    runner = TestRunner(args)
    exit_code = runner.run()
    sys.exit(exit_code)


if __name__ == "__main__":
    main()
