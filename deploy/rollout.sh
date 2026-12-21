#!/usr/bin/env bash
# Brings the Aptabase service of the compose stack up on one image version.
#
#   aptabase-rollout.sh <image reference>      e.g. ghcr.io/closedharmony/aptabase:<commit>
#
# The image must already be loaded on this host: the deploy workflow of the Aptabase repository streams
# it over SSH, because this server holds no registry credential. The version is written into .env as
# APTABASE_VERSION, which is what the compose file reads; the container is recreated, checked, and
# watched for half a minute; and when it does not come up the previous version is written back and
# the container recreated on it. Idempotent: run again to recreate the container on the same version.
set -Eeuo pipefail
D=/root/dockerData/luotopia
E=$D/.env
IMAGE=${1:?usage: $0 <image reference>}
REPO=${IMAGE%:*}
VERSION=${IMAGE##*:}
TS=$(date -u +%Y%m%dT%H%M%SZ)
fail() { echo "ERROR: $*" >&2; exit 1; }

val() { { grep -E -m 1 "^$1=" "$E" || true; } | cut -d= -f2- | tr -d '"\r'; }
pin() { sed -i -E "s|^APTABASE_VERSION=.*$|APTABASE_VERSION=$1|" "$E"; }
cid() { docker ps -q --filter 'name=^luotopia-aptabase$' | head -n 1; }
up() { ( cd "$D" && docker compose up -d --no-deps --force-recreate --pull never aptabase 2>&1 | tail -n 2 | sed 's/^/    compose: /' ); }
healthy() {   # the container is running and passes Docker's own health check
  local c; c=$(cid); [ -n "$c" ] || return 1
  [ "$(docker inspect --format '{{.State.Status}}' "$c")" = running ] || return 1
  [ "$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$c")" = healthy ] || return 1
}
serving() {   # answers the health request, and offers the OIDC sign-in alone
  [ "$(curl -s -o /dev/null -m 5 -w '%{http_code}' "$URL/api/v0/health" || true)" = 200 ] || return 1
  curl -s -m 5 "$URL/api/_auth/providers" 2>/dev/null | python3 -c 'import json, sys; d = json.load(sys.stdin); sys.exit(0 if d.get("oidc") is True and d.get("email") is False else 1)' 2>/dev/null
}
wait_up() { local t0=$SECONDS; while [ $((SECONDS - t0)) -lt "$1" ]; do healthy && serving && return 0; sleep 4; done; return 1; }
log_errors() { local c; c=$(cid); [ -n "$c" ] || return 0; { docker logs --since 5m "$c" 2>&1 | grep -E '"LogLevel":"(Error|Fatal|Critical)"|^Error:|Unhandled exception|fail:' | grep -v 'libgssapi_krb5' | head -n 5 | cut -c1-220 | sed 's/^/        /' || true; }; return 0; }

echo "==> Aptabase rollout of ${IMAGE}  ($(date -u +%H:%M:%SZ))"
docker image inspect "$IMAGE" >/dev/null 2>&1 || fail "${IMAGE} is not in the local image store — the deploy workflow streams it before it calls this script"
case "$VERSION" in *[!A-Za-z0-9._-]*|'') fail "the version part of the image reference has other characters than letters, digits, dots, underscores and dashes";; esac
CONFIGURED_REPO=$(val APTABASE_IMAGE)
[ "$REPO" = "${CONFIGURED_REPO:-ghcr.io/closedharmony/aptabase}" ] || fail "APTABASE_IMAGE in .env is ${CONFIGURED_REPO}, not ${REPO}: the compose file would not use this image"
BIND=$(val APTABASE_BIND); BIND=${BIND:-127.0.0.1}
PORT=$(val APTABASE_PORT); PORT=${PORT:-10020}
URL="http://${BIND}:${PORT}"
PREV=$(val APTABASE_VERSION)
[ -n "$PREV" ] || fail "APTABASE_VERSION is not set in .env"

step=0
calm=0; waited=0
while [ $waited -lt 300 ]; do
  # The swarm rollout is named with its directory, so that this script, aptabase-rollout.sh, is not counted itself.
  # grep answers 1 when nothing is left to exclude; with pipefail that must not end the script.
  n=$( { (pgrep -f 'docker (compose|stack) |docker service (update|create|rollback|scale|rm)|/rollout\.sh' || true) | grep -v -x -e "$$" -e "$PPID" || true; } | wc -l)
  if [ "$n" = 0 ]; then calm=$((calm + 5)); else calm=0; fi
  [ $calm -ge 10 ] && break
  sleep 5; waited=$((waited + 5))
done
[ $calm -ge 10 ] || fail "another deployment kept running for 5 minutes; nothing was changed"
echo "    no other deployment in flight (after ${waited} s); the service runs $(grep -c '^APTABASE_VERSION=' "$E") version line(s), pinned to ${PREV}"

echo "==> 1/3  pin .env to ${VERSION} and recreate the container"
cp -p "$E" "$E.before-aptabase-$TS"
chmod 600 "$E.before-aptabase-$TS"
pin "$VERSION"
check=$(val APTABASE_VERSION)
[ "$check" = "$VERSION" ] || { cat "$E.before-aptabase-$TS" > "$E"; fail "could not write the version into .env; the previous .env is back"; }
up

echo "==> 2/3  wait for it, check it, and watch it for 30 s"
if wait_up 150 && first=$(cid) && sleep 30 && [ "$(cid)" = "$first" ] && healthy && serving; then
  echo "    up, checked, and still up 30 s later: $(docker inspect --format '{{.Config.Image}}' "$first")"
else
  echo "    it did not come up or did not stay up:"
  docker ps -a --filter 'name=^luotopia-aptabase$' --format '      {{.Status}}' | head -n 2
  log_errors
  echo "==> 3/3  put the previous version back (${PREV})"
  pin "$PREV"
  up
  if wait_up 150; then echo "    back on ${PREV} and healthy"; else echo "    WARNING: the previous version does not answer either; the previous .env is kept as $E.before-aptabase-$TS"; fi
  exit 1
fi

echo "==> 3/3  summary"
echo "    APTABASE_VERSION: ${PREV} -> ${VERSION}"
echo "    image: $(docker image inspect --format '{{.Id}}' "$IMAGE" | cut -c8-19), container $(cid | cut -c1-12), published on ${BIND}:${PORT}"
echo "    sign-in as the instance offers it: $(curl -s -m 5 "$URL/api/_auth/providers")"
echo "    previous .env kept as $(basename "$E").before-aptabase-${TS}"
echo "rollout of ${IMAGE} finished"
