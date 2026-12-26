# Linux CI Image Pinning

The Linux test workflow consumes the GHCR image by immutable version tag and digest. Configure these repository
variables after the image workflow publishes a version:

- `LINUX_CI_IMAGE_VERSION`
- `LINUX_CI_IMAGE_DIGEST_X64`
- `LINUX_CI_IMAGE_DIGEST_ARM64`

The image workflow never publishes or consumes `latest`.

## Pull requests from forks

Forks can build and smoke-test images but cannot publish them to GHCR.
The resolver prefers a newly published manifest, then an existing image for the
exact PR and commit, then the three repository variables above.

When all three variables are empty on a fork PR, the resolver looks up the most
recent successful push run of `ci-build-linux-images.yml` on `core` using
`actions: read`. It inspects the published `v1.0.<run_id>` manifest and passes
the same digest-pinned reference to both architectures. Docker selects the
matching platform from the manifest.

If only some variables are set, the resolver lists the missing names and stops.
If the lookup fails, check that the core workflow has published a multi-platform
manifest and that the job can read the package, or configure all three variables.
