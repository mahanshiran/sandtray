# Sandtray two-user session testing

## Android devices and logs

The Mac has two dedicated Android 15 virtual devices, `Sandtray_QA_Therapist` and `Sandtray_QA_Client`. Each has a separate installation, account store and process. Start them from Android Studio Device Manager, or use the following commands with the Android SDK on this Mac.

```sh
sdk="$HOME/Library/Android/sdk"
"$sdk/emulator/emulator" -avd Sandtray_QA_Therapist -port 5580 -no-snapshot -no-window -no-audio -gpu swiftshader_indirect &
"$sdk/emulator/emulator" -avd Sandtray_QA_Client -port 5582 -no-snapshot -no-window -no-audio -gpu swiftshader_indirect &
```

The runner discovers roles by AVD name. To update the build, wait for each device to boot and install the intended ARM64 Sandtray APK using `adb -s SERIAL install -r PATH_TO_APK`. Check the device name with `adb -s SERIAL emu avd name` before installing.

Run from the project root. Each invocation uses a new directory and writes private files on the Mac.

```sh
run="$HOME/Library/Logs/Sandtray/session-soak/$(date -u +%Y%m%dT%H%M%SZ)"
caffeinate -i python3 tools/session-soak/android_pair.py --output "$run" --cycles 1 --background-seconds 60
```

Each cycle sends the client Home for the full interval while checking the therapist remains in the foreground, brings the client back, force-stops it and cold-launches it. It repeats the sequence with the therapist. `os_lifecycle_passed` means the OS checks and log capture passed. Authentication, joining the room and board convergence require separate evidence.

For an eight-hour capture while people or a separate UI driver operate the devices, run the following from the project root. Start the emulators independently and keep the Mac powered. The recorder writes to disk between chat turns. Closing the laptop lid, logging out or restarting the Mac can interrupt the run.

```sh
run="$HOME/Library/Logs/Sandtray/session-soak/$(date -u +%Y%m%dT%H%M%SZ)"
nohup caffeinate -i python3 tools/session-soak/android_pair.py --output "$run" --observe-seconds 28800 </dev/null >/dev/null 2>&1 &
```

Read `therapist.log`, `client.log` and `timeline.jsonl` during or after the run. Each app log follows the package UID across process restarts, uses epoch timestamps and rotates through up to eight 16 MiB files. The timeline records UTC and monotonic elapsed time. Latest lifecycle checkpoints and failure screenshots are kept per role. Use synthetic accounts and boards. Screenshots and raw logs can contain what the test users saw.

## Live-room acceptance scenario

Use an isolated API and TLS relay with a dedicated therapist, a linked test client, a scheduled session, and a known board. Both builds must point to that environment. Collect API, relay and both app logs under the same run ID. Record the device, build, role, network, room generation and every action. Keep account passwords and access tokens out of the timeline.

1. Join from both screens. Confirm both show the two expected participants. Grant the client editing rights. Place and move a miniature, then verify the change on the therapist screen.
2. Background the client for 60 seconds. Give the therapist editing rights as needed and change the board while the client is away. Foreground the client. Verify the missed edit, position and editing rights. Have the client make an authorized edit and verify it from the therapist side.
3. Reverse the roles. Capture roster, room generation, permissions and board state on both devices. Measure time to first successful peer-visible edit after resume. Record whether recovery happened automatically or needed a user action.
4. Force-quit and relaunch the client. Rejoin through the normal schedule screen. Repeat with the host. A host restart can publish a replacement room for the same appointment. Verify both users recover the intended board and that the stale room disappears. Explicitly ending the appointment is a separate action.
5. Repeat on separate networks with Wi-Fi/mobile switches, short network loss, screen lock, both users backgrounded, and process death. Verify both directions of Agora audio and video separately from board movement. Audio-disabled emulators cover OS lifecycle only.
6. Run the same short sequence repeatedly before extending to several hours. Record each attempt and its latency. Fail on missing logs, duplicated or lost edits, stale roles, one-way media or a deadline exceeded. A retry is another attempt and preserves the original failure.

The physical Apple runner below supplies board and permission assertions for an immediate session. The paired Android runner currently covers OS lifecycle and app log capture.

## Physical iPhone and Mac

The Apple runner uses the separate `com.mahanshiran.sandtray.physicaltest` QA app on both devices. Xcode installs and controls the iPhone over its trusted developer connection. The Mac runner launches its own Unity player and hides or activates its window through macOS. Device commands, Unity player state, relay traffic, and API responses have separate logs.

A QA-only Unity component in `apple/BoardProbe.cs.txt` submits login, room entry, permission changes, placement, and movement through Sandtray’s normal app code. It publishes a timestamped state file containing the room, role, peer count, and miniature identities and coordinates. The driver reads that file separately on each device. This tests application behavior using programmatic input. Physical taps and drags, cellular handoffs, and audio or video quality need separate tests.

The physical environment on this Mac lives under `~/Library/Application Support/SandtrayPhysicalQA`. It contains separate QA builds, the local backend and TLS relay, a synthetic account pair, and the certificate pinned by the QA players. The iPhone needs to be connected to Xcode, on a network that can reach the Mac’s staging address, and able to launch the app. Only one driver should control this pair at a time. Run from the Unity project directory and use fresh output directories.

```sh
stage="$HOME/Library/Application Support/SandtrayPhysicalQA"
run="$HOME/Library/Logs/Sandtray/session-soak/$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -m 700 -p "$run"
caffeinate -i python3 tools/session-soak/apple/capture_iphone.py \
  "$MOBILEDEVICE_TOOL" "$IPHONE_UDID" SandtrayQA "$run/iphone" --hours 9 &
caffeinate -i python3 tools/session-soak/apple/long_run.py \
  --hours 8 --alternate-mac-quit --output "$run/overnight" --udid "$IPHONE_UDID" \
  --mac-app "$stage/current/Sandtray QA.app" \
  --mac-data "$HOME/Library/Application Support/Mahanshiran QA/Sandtray QA/PhysicalQA" \
  --users "$stage/runtime/users.json" --phone-logs "$run/iphone"
```

`MOBILEDEVICE_TOOL` is the path to the installed pymobiledevice3 executable. `IPHONE_UDID` identifies the test phone in Xcode. Check the local listeners with `python3 tools/session-soak/apple/staging.py --check`. When all three are stopped, `python3 tools/session-soak/apple/staging.py` starts the prepared services. Keep them running. The certificate and local address must match both builds. The two role entries in the private users file each contain the QA login and password. Keep the Mac powered with the lid open. The run alternates which user goes into the background first, spends at least 60 seconds away per case, and also terminates and relaunches each app. Each trial uses a new board. Pass `--alternate-mac-quit` to the long-run supervisor to alternate normal quits and abrupt kills. The physical iPhone runner verifies the duration away using the paired pause and resume timestamps from Unity in the phone log. The Mac quits through its normal application quit action by default. Pass `--mac-quit-mode abrupt` to send SIGKILL immediately after the remote device confirms a move. A failed automatic reconnect stays recorded when an explicit room-code rejoin succeeds.

Read `overnight/summary.jsonl` for trial outcomes and `trial-*/timeline.jsonl` for command acknowledgments and state from both devices. Each trial captures per-process Mac and iPhone Unity logs. The iPhone QA build keeps the current and previous process logs on the device. The driver checks their process IDs and copies both into the trial folder. A separate on-device file records pause and resume times even if the live iOS log connection drops. The iPhone collector records any interruptions to the live stream. Staging API and relay logs live in `$stage/runtime`. Create an empty `STOP` file inside the overnight directory to finish after the current trial. The supervisor writes a final count when it exits.

Generate a readable report with `python3 tools/session-soak/apple/report.py "$run/overnight"`. Add `--follow` to refresh it until the supervisor finishes.

To keep the same board and hosted-session ID across repeated cycles, run `physical_pair.py` directly with the same device, app, account and log arguments, a fresh output folder and `--hours 8`. Use `--mac-quit-mode normal` or `--mac-quit-mode abrupt` for that run. Each restart must recover the last peer-visible move and allow a fresh edit in each direction. The long-run supervisor instead opens a new board for each trial and can alternate the two quit modes.

## Scheduled Sandtray Workflow

With the staging services running, use the scheduled QA build on the paired iPhone and the Mac build under `$stage/scheduled-list`. Set `IPHONE_UDID` to the paired device. Run one batch from the Unity project directory.

```sh
run="$HOME/Library/Logs/Sandtray/scheduled-workflow/$(date -u +%Y%m%dT%H%M%SZ)"
caffeinate -i python3 tools/session-soak/apple/scheduled_workflow.py \
  --therapist-forms --udid "$IPHONE_UDID" --output "$run"
```

The Mac drives the therapist's account, profile, scheduling and report forms. Two synthetic clients take turns on the iPhone. The first moves a miniature while the therapist watches, spends 60 seconds in the background, then rejoins after a forced quit and submits another edit. The second lets the five-minute timer expire. For the first report the Mac is terminated after the observation reaches its local draft. The therapist reopens Pending and saves without retyping. The driver checks the saved miniature in each final submission, the therapist's notification, and the authored report in Done. Each run preserves both players' logs, board checkpoints and a UTC timeline. The local file `private-qa-accounts.json` contains test account credentials.
