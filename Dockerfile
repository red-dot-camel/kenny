# kenny: one container on the NAS (docs/design.md, "Deployment on the NAS").
# Built on request only: docker build -t kenny:dev .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Kenny.Core/Kenny.Core.csproj src/Kenny.Core/
COPY src/Kenny.Web/Kenny.Web.csproj src/Kenny.Web/
RUN dotnet restore src/Kenny.Web/Kenny.Web.csproj
COPY src/ src/
RUN dotnet publish src/Kenny.Web/Kenny.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends ocrmypdf poppler-utils tesseract-ocr-deu tesseract-ocr-eng ghostscript \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# No COPY --chmod: the Docker on the NAS may build without BuildKit.
COPY deploy/smoke-test.sh /app/smoke-test.sh
COPY deploy/kenny.sh /app/kenny
RUN chmod 755 /app/smoke-test.sh /app/kenny \
    && mkdir -p /data/jobs && chown -R "$APP_UID" /data && chmod 700 /data/jobs
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Kenny__Jobs__Folder=/data/jobs
VOLUME /data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Kenny.Web.dll"]
