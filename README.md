# AdbQrPair

Pairs and connects an Android 11+ phone over Wi-Fi using a QR code.

## Download

Get `AdbQrPair.exe` from the [latest release](https://github.com/maihusam/adb-qr-pair/releases/latest).
The exe is not code-signed, so Windows may warn you the first time: choose **More info** >
**Run anyway**.

## Use

1. Put the phone and PC on the same Wi-Fi.
2. Run `AdbQrPair.exe`.
3. On the phone: Developer options > Wireless debugging > Pair device with QR code.
4. The window closes 2 seconds after the phone is connected.

If something fails, or nothing happens within 120 seconds, the window shows the error and a Retry
button. Retry generates a new QR code.

## Requirements

- Windows 10 or 11 (.NET Framework 4.8, included with Windows).
- `adb.exe` from Android SDK Platform-Tools. It is searched for next to `AdbQrPair.exe`, in a
  `platform-tools` folder beside it, on `PATH`, in `ANDROID_HOME` / `ANDROID_SDK_ROOT`, and in
  `%LOCALAPPDATA%\Android\Sdk`.

The tool never stops or restarts the adb server.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This uses the C# compiler that ships with Windows. No SDK or packages are needed.
