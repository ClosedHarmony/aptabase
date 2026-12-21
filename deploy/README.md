# Deploying this fork

This fork runs self-hosted: the image is `ghcr.io/closedharmony/aptabase`, built from the `Dockerfile`
at the root, and the instance is the `aptabase` service of the compose file in
[Luotopia-Server](https://github.com/ClosedWHU/Luotopia-Server) (`/root/dockerData/luotopia` on the server).
Nothing is deployed to Aptabase Cloud any more: the Tinybird deploys of upstream are gone from the
workflow, and so is its use of the ECR/App Runner path.

## On every push: `.github/workflows/ci.yml`

Tests, two checks that the Tinybird endpoints and the ClickHouse queries stay in step, a build for
amd64 and arm64, and the publish job: the image goes to GHCR as `main` and under the commit's full
hash, `ghcr.io/closedharmony/aptabase:<commit>`. The hash is the immutable name; it is the one
production runs.

## By hand: `.github/workflows/deploy.yml`

```
gh workflow run deploy.yml --ref <commit, branch or tag>
```

The same shape as the server's own CD. The server never pulls from a registry and holds no registry
credential, so the job pulls the commit's image itself, streams it to the server over SSH, and runs
[`rollout.sh`](rollout.sh) there. That script writes the version into the server's `.env`
(`APTABASE_VERSION`), recreates the container, waits for Docker's health check and the instance's
own health and sign-in endpoints, watches it for 30 seconds, and puts the previous version back when
it does not come up.

It needs four repository secrets: `DEPLOY_SSH_HOST`, `DEPLOY_SSH_PORT` (optional), `DEPLOY_SSH_USER`
and `DEPLOY_SSH_KEY`. These runners are GitHub's, so the host is the server's public address. Without
the secrets a run only says so.

Wait for the commit's `Aptabase CI` run to finish before deploying it: its publish job is what puts
the image in the registry.
