# Tests and releases

| When | What happens |
| --- | --- |
| A pull request opens or changes | [CI](../.github/workflows/ci.yml) runs the server and web tests, then builds and starts the Docker image on Intel/AMD and ARM |
| Something is merged to `main` | The same checks, then [Publish](../.github/workflows/publish.yml) pushes the image as `edge` |
| A version is released | The same checks, then the image is pushed as, for example, `1.2.3`, `1.2` and `latest`, and the README is copied to Docker Hub |

Nothing is published when a check fails. Until the setup below is done, the checks run and publishing is skipped.

## Set up Docker Hub, once

1. On [Docker Hub](https://hub.docker.com), create a public repository called `irrigation-caddy`.
2. In Docker's [account settings](https://app.docker.com/settings), open **Personal access tokens** and generate a token that may read, write and
   delete. Copy it, since it is shown once. Docker Hub needs the delete permission to let the workflow update the description.
   If the token has an end date, publishing stops working then.
3. On GitHub, open the repository's **Settings**, **Secrets and variables**, **Actions**:
   - On the **Secrets** tab, add `DOCKERHUB_TOKEN` with the token.
   - On the **Variables** tab, add `DOCKERHUB_USERNAME` with the Docker Hub username.

Never put the token in a file, an issue or a chat.

## Release a version

1. Set the new number in `Directory.Build.props` and merge that to `main`.
2. On GitHub, open **Releases**, **Draft a new release**. Create a tag with a `v` and the number, such as `v1.2.3`, on `main`.
   Press **Generate release notes**, then **Publish release**.
3. The **Actions** tab shows the progress. A version such as `v1.3.0-beta.1` is published under its own name and leaves `latest` alone.
