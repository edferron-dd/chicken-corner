# Build any service:  docker build --build-arg PROJECT=ChickenCorner.Web -t chickencorner-web .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY src/ ./src/
# Datadog.Trace.Bundle copies the tracer + native profiler into <output>/datadog/<rid>/
RUN dotnet publish src/${PROJECT}/${PROJECT}.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG PROJECT
# Datadog .NET automatic instrumentation (CLR profiler). Unified service tags
# (DD_SERVICE/DD_ENV/DD_VERSION/DD_TAGS) are set per task in infra/terraform/ecs.tf.
ENV PROJECT_DLL=${PROJECT}.dll \
    ASPNETCORE_URLS=http://+:8080 \
    CORECLR_ENABLE_PROFILING=1 \
    CORECLR_PROFILER={846F5F1C-F9AE-4B07-969E-05C98BC120A5} \
    DD_DOTNET_TRACER_HOME=/app/datadog \
    DD_LOGS_INJECTION=true \
    DD_RUNTIME_METRICS_ENABLED=true
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
# Pick the native profiler for this CPU architecture (Fargate ARM64 or x86_64).
ENTRYPOINT ["sh", "-c", "case $(uname -m) in aarch64|arm64) D=linux-arm64;; *) D=linux-x64;; esac; export CORECLR_PROFILER_PATH=/app/datadog/$D/Datadog.Trace.ClrProfiler.Native.so; exec dotnet $PROJECT_DLL"]
