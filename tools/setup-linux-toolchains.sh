#!/usr/bin/env bash
# Install host C, mingw PE driver link, OpenJDK, Android SDK 35, NDK clang.
# Idempotent. Does not skip tests. Caps unchanged.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SDK="${ANDROID_SDK_ROOT:-${ANDROID_HOME:-$HOME/android-sdk}}"
JAVA_CANDIDATES=(
  "${JAVA_HOME:-}"
  /usr/lib/jvm/java-21-openjdk-amd64
  /usr/lib/jvm/java-17-openjdk-amd64
  /usr/lib/jvm/default-java
)
JAVA_HOME_RESOLVED=""
for j in "${JAVA_CANDIDATES[@]}"; do
  if [[ -n "$j" && -x "$j/bin/java" ]]; then
    JAVA_HOME_RESOLVED="$j"
    break
  fi
done
if [[ -z "$JAVA_HOME_RESOLVED" ]]; then
  echo "need OpenJDK (java + keytool). apt install openjdk-21-jdk" >&2
  exit 1
fi
export JAVA_HOME="$JAVA_HOME_RESOLVED"
export PATH="$JAVA_HOME/bin:$PATH"

need_pkg() {
  command -v "$1" >/dev/null 2>&1
}

if ! need_pkg gcc && ! need_pkg clang && ! need_pkg cc; then
  sudo apt-get update -y
  sudo apt-get install -y build-essential
fi
if ! need_pkg x86_64-w64-mingw32-gcc; then
  sudo apt-get update -y
  sudo apt-get install -y gcc-mingw-w64-x86-64
fi
if ! need_pkg lld && ! need_pkg ld.lld; then
  sudo apt-get update -y
  sudo apt-get install -y lld || true
fi
if ! need_pkg unzip || ! need_pkg wget; then
  sudo apt-get update -y
  sudo apt-get install -y unzip wget
fi

mkdir -p "$SDK"
CLT="$SDK/cmdline-tools/latest"
if [[ ! -x "$CLT/bin/sdkmanager" ]]; then
  tmp="$(mktemp -d)"
  wget -q -O "$tmp/clt.zip" "https://dl.google.com/android/repository/commandlinetools-linux-11076708_latest.zip"
  unzip -q "$tmp/clt.zip" -d "$tmp"
  mkdir -p "$SDK/cmdline-tools"
  rm -rf "$CLT"
  mv "$tmp/cmdline-tools" "$CLT"
  rm -rf "$tmp"
fi
export ANDROID_SDK_ROOT="$SDK"
export ANDROID_HOME="$SDK"
yes | "$CLT/bin/sdkmanager" --sdk_root="$SDK" --licenses >/tmp/android-licenses.log || true
"$CLT/bin/sdkmanager" --sdk_root="$SDK" \
  "platforms;android-35" \
  "build-tools;35.0.0" \
  "ndk;27.2.12479018"

NDK=""
if [[ -x "$SDK/ndk/27.2.12479018/toolchains/llvm/prebuilt/linux-x86_64/bin/clang" ]]; then
  NDK="$SDK/ndk/27.2.12479018"
fi
if [[ -z "$NDK" ]]; then
  echo "NDK clang missing under $SDK/ndk" >&2
  exit 1
fi
export ANDROID_NDK_HOME="$NDK"
export ANDROID_NDK_ROOT="$NDK"

AAPT="$(ls -d "$SDK"/build-tools/*/aapt 2>/dev/null | tail -1 || true)"
test -n "$AAPT" && test -x "$AAPT"
test -f "$SDK/platforms/android-35/android.jar"
test -x "$NDK/toolchains/llvm/prebuilt/linux-x86_64/bin/clang"
need_pkg x86_64-w64-mingw32-gcc
need_pkg gcc || need_pkg clang || need_pkg cc

ENVF="$ROOT/data/linux-toolchains.env"
mkdir -p "$ROOT/data"
cat > "$ENVF" <<EOF
export JAVA_HOME=$JAVA_HOME
export ANDROID_SDK_ROOT=$SDK
export ANDROID_HOME=$SDK
export ANDROID_NDK_HOME=$NDK
export ANDROID_NDK_ROOT=$NDK
export PATH=$JAVA_HOME/bin:\$PATH
EOF
echo "wrote $ENVF"
echo "JAVA_HOME=$JAVA_HOME"
echo "ANDROID_SDK_ROOT=$SDK"
echo "ANDROID_NDK_HOME=$NDK"
echo "PASS_AFTER linux toolchains for apk, android .so, mingw driver, host C"
