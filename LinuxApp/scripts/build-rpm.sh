#!/usr/bin/env bash
set -euo pipefail

# 在 AlmaLinux 10 / RHEL 10 主机上将已发布的自包含目录打包为原生 RPM 安装包。
# 用法：./build-rpm.sh <publish_dir> <spec_file> <desktop_file> <icon_file> <version> [out_dir]

PUBLISH_DIR="${1:?missing publish_dir}"
SPEC_FILE="${2:?missing spec_file}"
DESKTOP_FILE="${3:?missing desktop_file}"
ICON_FILE="${4:?missing icon_file}"
VERSION="${5:-0.1.0}"
OUT_DIR="${6:-$(pwd)/rpm-out}"

TOPDIR="$(mktemp -d /tmp/zhengshi-wms-rpmbuild.XXXXXX)"
trap 'rm -rf "$TOPDIR"' EXIT

mkdir -p "$TOPDIR"/{BUILD,RPMS,SOURCES,SPECS,SRPMS} "$OUT_DIR"

rpmbuild -bb "$SPEC_FILE" \
  --define "_topdir $TOPDIR" \
  --define "_app_version $VERSION" \
  --define "_publish_dir $(readlink -f "$PUBLISH_DIR")" \
  --define "_desktop_file $(readlink -f "$DESKTOP_FILE")" \
  --define "_icon_file $(readlink -f "$ICON_FILE")"

find "$TOPDIR/RPMS" -type f -name '*.rpm' -exec cp -v {} "$OUT_DIR"/ \;
echo "RPM build complete -> $OUT_DIR"
