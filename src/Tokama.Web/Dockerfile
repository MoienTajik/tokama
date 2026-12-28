# Build from the repository root:  docker build -f src/Tokama.Web/Dockerfile -t tokama-web .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /repo

COPY .config/dotnet-tools.json .config/
RUN dotnet tool restore

# Restore first, so the layer is cached until a project file or a package version changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Tokama/Tokama.csproj src/Tokama/
COPY src/Tokama.Web/Tokama.Web.csproj src/Tokama.Web/
RUN dotnet restore src/Tokama.Web/Tokama.Web.csproj

COPY .editorconfig ./
COPY src/Tokama/ src/Tokama/
COPY src/Tokama.Web/ src/Tokama.Web/
# The release's version, such as 1.4.2. 0.0.0 is a build that nobody released: it never looks for a new one.
ARG VERSION=0.0.0
RUN dotnet publish src/Tokama.Web/Tokama.Web.csproj -c Release --no-restore -p:Version="$VERSION" -o /app
# The command "tokama": the program that runs Tokama.Web.dll in its own folder, under a second name. The assembly keeps
# its name, because tokama.dll and Tokama.dll are one file on a Mac.
RUN cp /app/Tokama.Web /app/tokama
# The data folder, for the copy below: the image has no shell to make it.
RUN mkdir -p /data

# The EF Core migrations bundle: one self-contained executable. A deployment runs it as /app/efbundle before the app starts,
# with no arguments; the design-time factory reads ConnectionStrings__Migrations (the image has no shell to expand it).
RUN case "$TARGETARCH" in arm64) rid=linux-arm64 ;; *) rid=linux-x64 ;; esac \
 && dotnet ef migrations bundle --project src/Tokama/Tokama.csproj --startup-project src/Tokama.Web/Tokama.Web.csproj \
      --configuration Release --self-contained --target-runtime "$rid" --output /bundle/efbundle

# Chiseled "-extra" image: ICU and time zone data included, small, no shell, runs as the non-root user "app" (UID 1654).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
COPY --from=build /bundle/efbundle ./efbundle
# A new named volume takes its owner from the image: the app's user.
COPY --from=build --chown=1654:1654 /data /data
USER app
# The image has no shell: "docker exec <container> tokama reset-password" finds the program here.
ENV PATH=/app:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
# The app listens on $PORT when it is set, otherwise on 8080.
EXPOSE 8080
ENTRYPOINT ["dotnet", "Tokama.Web.dll"]
