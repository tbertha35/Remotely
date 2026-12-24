FROM mcr.microsoft.com/dotnet/aspnet:10.0

RUN apt-get update \
  && apt-get install -y --no-install-recommends curl \
  && rm -rf /var/lib/apt/lists/*

COPY Server/bin/publish /app
WORKDIR /app

# The app runs as a non-root user and can only write to AppData.
RUN mkdir -p /app/AppData && chown -R $APP_UID:$APP_UID /app/AppData
USER $APP_UID

ENV ASPNETCORE_HTTP_PORTS=5000
EXPOSE 5000

ENTRYPOINT ["dotnet", "Remotely_Server.dll"]

HEALTHCHECK \
  CMD curl -f http://localhost:${ASPNETCORE_HTTP_PORTS}/api/healthcheck || exit 1
