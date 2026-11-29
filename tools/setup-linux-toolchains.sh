#!/usr/bin/env bash
# Install Linux host compilers so xUnit toolchain facts do not skip or fail:
# gcc/clang (build c), mingw (build driver .sys), Android NDK clang (build android).
set -euo pipefail
if command -v apt-get >/dev/null 2>&1; then
  sudo apt-get update -y
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y gcc clang gcc-mingw-w64 unzip wget
fi
NDK_ROOT="${ANDROID_NDK_HOME:-${ANDROID_NDK_ROOT:-$HOME/android-ndk}}"
if [[ ! -x "$NDK_ROOT/toolchains/llvm/prebuilt/linux-x86_64/bin/clang" ]]; then
  mkdir -p "$HOME"
  ver="android-ndk-r27c-linux"
  zip="/tmp/${ver}.zip"
  if [[ ! -f "$zip" ]]; then
    wget -q -O "$zip" "https://dl.google.com/android/repository/${ver}.zip"
  fi
  unzip -q -o "$zip" -d "$HOME"
  NDK_ROOT="$HOME/android-ndk-r27c"
fi
echo "ANDROID_NDK_HOME=$NDK_ROOT"
echo "export ANDROID_NDK_HOME=$NDK_ROOT"
echo "export ANDROID_NDK_ROOT=$NDK_ROOT"
echo "export PATH=$NDK_ROOT/toolchains/llvm/prebuilt/linux-x86_64/bin:\$PATH"
