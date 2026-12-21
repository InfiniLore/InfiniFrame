FROM ubuntu:26.04

ARG TARGETARCH
ENV DEBIAN_FRONTEND=noninteractive \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=true \
    NUGET_XMLDOC_MODE=skip \
    PATH=/opt/cmake/bin:$PATH

COPY tool-versions.json /tool-versions.json

RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates \
    curl \
    gnupg \
    jq \
    ubuntu-keyring \
    python3 \
    python3-venv \
    && mkdir -p /etc/apt/keyrings \
    && curl -fsSL https://deb.nodesource.com/gpgkey/nodesource-repo.gpg.key | gpg --dearmor -o /etc/apt/keyrings/nodesource.gpg \
    && node_major=$(jq -r '.nodeMajor' /tool-versions.json) \
    && echo "deb [signed-by=/etc/apt/keyrings/nodesource.gpg] https://deb.nodesource.com/node_${node_major}.x nodistro main" > /etc/apt/sources.list.d/nodesource.list

# Language runtimes and native build tooling.
RUN apt-get update && apt-get install -y --no-install-recommends \
    nodejs \
    build-essential \
    clang \
    git \
    llvm \
    ninja-build \
    pkg-config \
    tar \
    unzip \
    zip

COPY global.json /global.json
ARG DOTNET_SDK_CACHE_BUST=local

# Cache the SDK install independently from OS packages and deliberately refresh the
# floating channel versions for every generated image. Install the exact global.json
# SDK as well so the image always satisfies the repository's SDK resolver.
RUN set -eu; \
    echo "Refreshing .NET SDKs with cache key ${DOTNET_SDK_CACHE_BUST}"; \
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh; \
    dotnet_first=1; \
    for channel in $(jq -r '.dotnet[]' /tool-versions.json); do \
        if [ "$dotnet_first" = 1 ]; then \
            bash /tmp/dotnet-install.sh --channel "$channel" --install-dir /usr/share/dotnet; \
            dotnet_first=0; \
        else \
            bash /tmp/dotnet-install.sh --channel "$channel" --install-dir /usr/share/dotnet --skip-non-versioned-files; \
        fi; \
    done; \
    global_sdk_version="$(jq -r '.sdk.version' /global.json)"; \
    bash /tmp/dotnet-install.sh --version "$global_sdk_version" --install-dir /usr/share/dotnet --skip-non-versioned-files; \
    ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet; \
    case "$TARGETARCH" in amd64) pwsh_arch=x64 ;; arm64) pwsh_arch=arm64 ;; *) echo "Unsupported architecture: $TARGETARCH" >&2; exit 1 ;; esac; \
    powershell_version="$(jq -r '.powershell' /tool-versions.json)"; \
    curl -fsSL "https://github.com/PowerShell/PowerShell/releases/download/v${powershell_version}/powershell-${powershell_version}-linux-${pwsh_arch}.tar.gz" -o /tmp/powershell.tar.gz; \
    mkdir -p /opt/microsoft/powershell/7; \
    tar -xzf /tmp/powershell.tar.gz -C /opt/microsoft/powershell/7; \
    ln -sf /opt/microsoft/powershell/7/pwsh /usr/local/bin/pwsh; \
    rm -f /tmp/powershell.tar.gz /tmp/dotnet-install.sh

# GTK4/WebKitGTK6, X11, Wayland, and software-rendering dependencies.
RUN apt-get update && apt-get install -y --no-install-recommends \
    at-spi2-core \
    dbus-x11 \
    fonts-liberation \
    gsettings-desktop-schemas \
    libegl1 \
    libepoxy-dev \
    libgdk-pixbuf-2.0-dev \
    libgl1-mesa-dri \
    libglib2.0-bin \
    libglib2.0-dev \
    libgtk-4-dev \
    libharfbuzz-dev \
    libnotify-dev \
    libnotify4 \
    libpango1.0-dev \
    libwebkitgtk-6.0-dev \
    libwayland-dev \
    libx11-dev \
    mesa-utils \
    openbox \
    weston \
    x11-utils \
    x11-xserver-utils \
    xfonts-base \
    xvfb

# WebKit's bubblewrap sandbox needs unprivileged user namespaces, which the CI job
# container does not allow: Docker's default seccomp profile blocks
# unshare(CLONE_NEWUSER), so bwrap fails with "Creating new namespace failed:
# Operation not permitted". WebKit launches xdg-dbus-proxy inside that sandbox and
# treats the failure as fatal (g_error "Failed to fully launch dbus-proxy"), which
# aborts the whole test host with SIGABRT.
#
# WebKit only detects containers through /run/.containerenv and never looks for
# Docker's /.dockerenv, so it does not notice it is already containerised. Creating
# the marker lets WebKit's own container probe run: it tries bubblewrap, sees that
# it cannot work here, and disables the sandbox for this container instead of
# aborting. The sandbox stays enabled if bubblewrap ever becomes usable in CI.
RUN mkdir -p /run && touch /run/.containerenv

# Optional native crash diagnostics and the pinned CMake release.
RUN apt-get update && apt-get install -y --no-install-recommends \
    file \
    gdb \
    libc6-dbg \
    strace \
    && python3 -m venv /opt/cmake \
    && /opt/cmake/bin/pip install --no-cache-dir --upgrade pip \
    && cmake_version=$(jq -r '.cmake' /tool-versions.json) \
    && /opt/cmake/bin/pip install --no-cache-dir "cmake==${cmake_version}" \
    && rm -rf /var/lib/apt/lists/*

COPY .github/ci/linux-image/smoke-test.sh /usr/local/bin/infiniframe-linux-ci-smoke
COPY tool-versions.json /usr/share/infiniframe/tool-versions.json
COPY global.json /usr/share/infiniframe/global.json
RUN chmod 0755 /usr/local/bin/infiniframe-linux-ci-smoke

CMD ["/usr/local/bin/infiniframe-linux-ci-smoke"]
