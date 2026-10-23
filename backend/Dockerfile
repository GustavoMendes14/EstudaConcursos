FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:0d99ebf1ccad15037b5c98c9fe8979d6b8dbac23812feae2277a0b277b5c5ffa AS build
WORKDIR /src
COPY EstudaConcursos.Api.csproj ./
RUN dotnet restore EstudaConcursos.Api.csproj
COPY . ./
RUN dotnet publish EstudaConcursos.Api.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:d5633778c754e89a386882eddf8dbee6942447a8a4b8267c19cf1e1158d0b0ac AS runtime
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out ./
RUN mkdir -p /app/uploads /app/private/chatgpt /home/app/.aspnet/DataProtection-Keys \
    && chmod 700 /app/private/chatgpt \
    && chown -R app:app /app/uploads /app/private /home/app/.aspnet
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "EstudaConcursos.Api.dll"]
