# syntax=docker/dockerfile:1

# 1. Build the web app.
FROM node:26-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

# 2. Build and publish the API. global.json and Directory.Build.props are part of the build.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/TicketFlow.Domain/TicketFlow.Domain.csproj src/TicketFlow.Domain/
COPY src/TicketFlow.Api/TicketFlow.Api.csproj src/TicketFlow.Api/
RUN dotnet restore src/TicketFlow.Api/TicketFlow.Api.csproj
COPY src/ src/
RUN dotnet publish src/TicketFlow.Api/TicketFlow.Api.csproj \
    --configuration Release --no-restore --output /app

# 3. Runtime image: the API serves the built web app from wwwroot and runs as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
# Keys that protect the session cookie. Keeping them in a volume lets sessions survive a restart.
RUN mkdir -p /data/keys && chown -R app:app /data
VOLUME /data/keys
USER app
ENV ASPNETCORE_URLS=http://+:8080 \
    DataProtection__KeysDirectory=/data/keys
EXPOSE 8080
# `database migrate`, `demo seed` and `users create` run through the same entry point.
ENTRYPOINT ["dotnet", "TicketFlow.Api.dll"]
