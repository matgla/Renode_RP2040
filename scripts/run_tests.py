#!/usr/bin/python3

import os
from pathlib import Path
from subprocess import run, Popen, PIPE
from argparse import ArgumentParser
import sys
import shutil
import concurrent.futures
from concurrent.futures import ThreadPoolExecutor, wait
from collections import deque
import multiprocessing
import time
import subprocess
import signal
import psutil

import renode_temp
import repo_lock


STATUS_INTERVAL_SECONDS = 30


def kill_process_tree(pid, including_parent=True):
    """Kill a process and all its children."""
    try:
        parent = psutil.Process(pid)
        children = parent.children(recursive=True)
        
        # Kill children first
        for child in children:
            try:
                child.terminate()
            except psutil.NoSuchProcess:
                pass
        
        # Wait for children to terminate
        gone, alive = psutil.wait_procs(children, timeout=3)
        
        # Force kill any remaining children
        for child in alive:
            try:
                child.kill()
            except psutil.NoSuchProcess:
                pass
        
        # Kill parent if requested
        if including_parent:
            try:
                parent.terminate()
                parent.wait(timeout=3)
            except (psutil.NoSuchProcess, psutil.TimeoutExpired):
                try:
                    parent.kill()
                except psutil.NoSuchProcess:
                    pass
    except psutil.NoSuchProcess:
        pass


def get_physical_cores():
    """Get number of physical CPU cores (excluding hyperthreading)."""
    try:
        # Try using lscpu first (most reliable)
        result = subprocess.run(['lscpu', '-p=Core'], capture_output=True, text=True)
        if result.returncode == 0:
            # Count unique core IDs (excluding header lines starting with #)
            cores = set()
            for line in result.stdout.strip().split('\n'):
                if line and not line.startswith('#'):
                    cores.add(line.strip())
            return len(cores)
    except FileNotFoundError:
        pass

    try:
        # Fallback: parse /proc/cpuinfo
        with open('/proc/cpuinfo', 'r') as f:
            cores = set()
            current_physical_id = None
            current_core_id = None
            for line in f:
                if line.startswith('physical id'):
                    current_physical_id = line.split(':')[1].strip()
                elif line.startswith('core id'):
                    current_core_id = line.split(':')[1].strip()
                elif line.strip() == '' and current_physical_id is not None and current_core_id is not None:
                    cores.add(f"{current_physical_id}:{current_core_id}")
                    current_physical_id = None
                    current_core_id = None
            if cores:
                return len(cores)
    except Exception:
        pass

    # Final fallback: use half of logical cores (typical HT ratio)
    logical = multiprocessing.cpu_count()
    return max(1, logical // 2)


def resolve_test_file(tests_dir, file_argument):
    if file_argument is None:
        return tests_dir / "tests.yaml"

    candidate = Path(file_argument)
    if not candidate.is_absolute():
        candidate = Path.cwd() / candidate

    return candidate.resolve()


def load_tests(tests_dir, test_file):
    tests_to_run = []

    with open(test_file, "r") as file:
        for raw_line in file.readlines():
            line = raw_line.strip()
            if not line or line.startswith("#"):
                continue

            if not line.startswith("-"):
                continue

            relative_path = line.removeprefix("-").strip()
            tests_to_run.append(str((tests_dir / relative_path).resolve()))

    return tests_to_run


def format_elapsed(seconds):
    seconds = max(0, int(seconds))
    minutes, seconds = divmod(seconds, 60)
    hours, minutes = divmod(minutes, 60)

    if hours:
        return f"{hours}h {minutes}m {seconds}s"

    if minutes:
        return f"{minutes}m {seconds}s"

    return f"{seconds}s"


def print_running_tests(running_tests, queued_count):
    if not running_tests:
        return

    print(
        f"... Waiting on {len(running_tests)} running test(s); {queued_count} queued:",
        flush=True,
    )
    for test_path, elapsed in sorted(running_tests, key=lambda item: item[1], reverse=True):
        print(f"    - {test_path} ({format_elapsed(elapsed)})", flush=True)


REPO_DIR = Path(os.path.dirname(os.path.realpath(__file__))).parent


def test_results_directory(test, output_dir):
    """Per-test results directory, so tests running in parallel never share robot_output.xml, logs or snapshots."""
    root = Path(output_dir) if output_dir else REPO_DIR / "output" / "integration"
    test_path = Path(test).resolve()
    try:
        name = test_path.relative_to(REPO_DIR / "tests").with_suffix("")
    except ValueError:
        name = Path(test_path.stem)
    return root / name


def collect_failure_artifacts(results_dir):
    """Copy logs and snapshots of failed attempts to <repo>/output/logs and <repo>/output/snapshots, where CI picks them up."""
    for kind in ("logs", "snapshots"):
        source = results_dir / kind
        if source.is_dir():
            shutil.copytree(source, REPO_DIR / "output" / kind, dirs_exist_ok=True)


def run_test(command, test, retries, output_dir=None, timeout=300, status_interval=STATUS_INTERVAL_SECONDS, status_callback=None):
    """Run a single test with retries and proper process cleanup."""
    # renode-test on Linux/macOS appends "-r $(pwd)" after our arguments, overriding any -r we pass, while the Windows
    # script lets ours win. Run it from the per-test directory and pass -r as well, so both point to the same place.
    results_dir = test_results_directory(test, output_dir)
    shutil.rmtree(results_dir, ignore_errors=True)
    results_dir.mkdir(parents=True, exist_ok=True)

    passed = False
    output_buffer = []
    attempts = 0
    test_start = time.time()
    processes_to_cleanup = []

    try:
        for attempt in range(1, retries + 1):
            attempts = attempt
            cmd = [command, test, '-r', str(results_dir)]

            # Every attempt also removes the temporary files of a Renode killed before
            env = renode_temp.environment()

            # Use Popen for better process control
            process = Popen(cmd, env=env, stdout=PIPE, stderr=PIPE, text=True, cwd=results_dir)
            processes_to_cleanup.append(process.pid)
            
            try:
                attempt_start = time.monotonic()
                while True:
                    elapsed_in_attempt = time.monotonic() - attempt_start
                    remaining_timeout = timeout - elapsed_in_attempt
                    if remaining_timeout <= 0:
                        raise subprocess.TimeoutExpired(cmd, timeout)

                    try:
                        stdout, stderr = process.communicate(timeout=min(status_interval, remaining_timeout))
                        if stdout:
                            output_buffer.append(stdout)
                        if stderr:
                            output_buffer.append(stderr)

                        if process.returncode == 0:
                            passed = True
                        break
                    except subprocess.TimeoutExpired:
                        if status_callback is not None:
                            status_callback(test, time.time() - test_start, attempt)
            except subprocess.TimeoutExpired:
                # Test timed out - kill the process tree
                print(f"Test {test} timed out after {timeout}s, killing process tree...", flush=True)
                kill_process_tree(process.pid)
                output_buffer.append(f"TIMEOUT: Test exceeded {timeout} seconds")
                try:
                    stdout, stderr = process.communicate(timeout=5)
                    if stdout:
                        output_buffer.append(stdout)
                    if stderr:
                        output_buffer.append(stderr)
                except subprocess.TimeoutExpired:
                    process.kill()
            finally:
                # Ensure process is cleaned up from our tracking list
                if process.pid in processes_to_cleanup:
                    processes_to_cleanup.remove(process.pid)
                
                # Double-check the process is really gone
                if process.poll() is None:
                    try:
                        kill_process_tree(process.pid)
                    except:
                        pass

            if passed:
                break
    finally:
        # Final cleanup - ensure no lingering processes from this test
        for pid in processes_to_cleanup:
            try:
                kill_process_tree(pid)
            except:
                pass

    collect_failure_artifacts(results_dir)

    elapsed = time.time() - test_start
    return passed, test, output_buffer, elapsed, attempts


def main():
    def signal_handler(signum, frame):
        """Stop the tests started by this process, and only them."""
        print(f"\nReceived signal {signum}, cleaning up processes...", flush=True)
        kill_process_tree(os.getpid(), including_parent=False)
        # sys.exit would wait for worker threads, which start the next attempts
        os._exit(128 + signum)

    # Register signal handlers
    signal.signal(signal.SIGINT, signal_handler)
    signal.signal(signal.SIGTERM, signal_handler)

    parser = ArgumentParser()
    parser.add_argument("-f", "--file", action="append", help="Path to yaml file with tests, may be given multiple times")
    parser.add_argument("-r", "--retry", type=int, default=1, help="Number of retries of tests if failed")
    parser.add_argument("-e", "--renode_test", default="renode-test", help="renode-test executable path")
    parser.add_argument("-j", "--threads", type=int, default=None, help="Number of parallel jobs for tests (0 for sequential, default is physical CPU cores)")
    parser.add_argument("-o", "--output", default=None, help="Output directory for test results")
    parser.add_argument("-v", "--verbose", action="store_true", help="Verbose output")
    parser.add_argument("-t", "--timeout", type=int, default=300, help="Timeout per test in seconds (default: 300)")

    args, _ = parser.parse_known_args()

    repo_lock.acquire(" ".join(sys.argv))

    tests_dir = REPO_DIR / "tests"
    test_files = [resolve_test_file(tests_dir, f) for f in (args.file or [None])]
    for test_file in test_files:
        print("Running tests from:", test_file, flush=True)
    runner = shutil.which(args.renode_test)
    print("Using runner:", runner, flush=True)
    failed_tests=0
    passed_tests=0
    failed_names=[]
    physical_cores = get_physical_cores()

    # Determine thread count
    thread_count = args.threads
    if thread_count is None:
        thread_count = physical_cores
        print(f"Using parallel jobs: {thread_count} (physical cores)", flush=True)
    else:
        print("Using parallel jobs:", thread_count, flush=True)

    # Track timing
    start_time = time.time()

    # Create output directory if specified
    output_dir = args.output
    if output_dir:
        output_path = Path(output_dir)
        output_path.mkdir(parents=True, exist_ok=True)
        # Convert to absolute path
        output_dir = str(output_path.resolve())
        print("Output directory:", output_dir, flush=True)

    tests_to_run = [test for test_file in test_files for test in load_tests(tests_dir, test_file)]

    if thread_count < 0:
        print("Thread count cannot be negative", flush=True)
        sys.exit(2)

    if thread_count > 0:
        thread_count = min(thread_count, len(tests_to_run))

    print(f"Found {len(tests_to_run)} tests to run", flush=True)

    if thread_count > 0:
        print(f"Scheduling at most {thread_count} tests concurrently (physical cores detected: {physical_cores})", flush=True)

    if thread_count != 0:
        # Tests already run in external processes via renode-test, so threads are
        # sufficient here and avoid lingering multiprocessing helper processes.
        with ThreadPoolExecutor(max_workers=thread_count) as executor:
            # Use a queue to control submission rate - only submit when slots are available
            pending_tests = deque(tests_to_run)
            futures = {}
            future_started_at = {}
            started_tests = 0
            next_status_at = time.monotonic() + STATUS_INTERVAL_SECONDS

            def submit_test(test_path):
                nonlocal started_tests

                started_tests += 1
                active_jobs = len(futures) + 1
                print(f">>> [{started_tests}/{len(tests_to_run)}] Starting test (active {active_jobs}/{thread_count}): {test_path}", flush=True)
                future = executor.submit(run_test, str(runner), test_path, args.retry, output_dir, args.timeout)
                futures[future] = test_path
                future_started_at[future] = time.monotonic()

            # Submit initial batch up to max_workers
            for _ in range(min(thread_count, len(pending_tests))):
                submit_test(pending_tests.popleft())

            # Process completed tests and submit new ones as slots free up
            while futures:
                timeout = max(0, next_status_at - time.monotonic())
                done, _ = wait(futures, timeout=timeout, return_when=concurrent.futures.FIRST_COMPLETED)

                if not done:
                    running_tests = [
                        (test_path, time.monotonic() - future_started_at[future])
                        for future, test_path in futures.items()
                    ]
                    print_running_tests(running_tests, len(pending_tests))
                    next_status_at = time.monotonic() + STATUS_INTERVAL_SECONDS
                    continue

                for future in done:
                    test = futures.pop(future)
                    future_started_at.pop(future, None)
                    passed, _, output_buffer, elapsed, attempts = future.result()
                    status = "PASS" if passed else "FAIL"
                    print(f"<<< [{status}] {test} ({elapsed:.2f}s, attempts={attempts})", flush=True)

                    # Print output now that test is complete
                    if args.verbose or not passed:
                        if output_buffer:
                            print("\n".join(output_buffer), end='', flush=True)

                    if passed:
                        passed_tests += 1
                    else:
                        failed_tests += 1
                        failed_names.append(test)

                    # Submit next test if available
                    if pending_tests:
                        submit_test(pending_tests.popleft())

                if futures and time.monotonic() >= next_status_at:
                    running_tests = [
                        (test_path, time.monotonic() - future_started_at[future])
                        for future, test_path in futures.items()
                    ]
                    print_running_tests(running_tests, len(pending_tests))
                    next_status_at = time.monotonic() + STATUS_INTERVAL_SECONDS
    else:
        # Sequential execution
        def print_sequential_waiting(test_path, elapsed, attempt):
            print(
                f"... Waiting on test: {test_path} ({format_elapsed(elapsed)}, attempt {attempt}/{args.retry})",
                flush=True,
            )

        for index, test in enumerate(tests_to_run, start=1):
            print(f">>> [{index}/{len(tests_to_run)}] Starting test: {test}", flush=True)
            passed, test_name, output_buffer, elapsed, attempts = run_test(
                str(runner),
                test,
                args.retry,
                output_dir,
                args.timeout,
                status_callback=print_sequential_waiting,
            )
            status = "PASS" if passed else "FAIL"
            print(f"<<< [{status}] {test_name} ({elapsed:.2f}s, attempts={attempts})", flush=True)

            if args.verbose or not passed:
                if output_buffer:
                    print("\n".join(output_buffer), end='', flush=True)

            if passed:
                passed_tests += 1
            else:
                failed_tests += 1
                failed_names.append(test)

    # Calculate elapsed time
    elapsed = time.time() - start_time
    minutes = int(elapsed // 60)
    seconds = int(elapsed % 60)

    print("\n" + "="*60, flush=True)
    print(f"Test Results: {passed_tests}/{failed_tests + passed_tests} passed in {minutes}m {seconds}s", flush=True)
    if failed_tests > 0:
        print(f"Failed tests ({failed_tests}):", flush=True)
        for test in failed_names:
           print("  - " + str(test), flush=True)
        sys.exit(-1)
    else:
        print("All tests passed!", flush=True)


if __name__ == '__main__':
    main()
