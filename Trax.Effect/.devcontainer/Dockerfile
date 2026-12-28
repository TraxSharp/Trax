FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60
RUN apt-get update && apt-get install -y git
# Matches the Microsoft.EntityFrameworkCore pin in Directory.Packages.props.
RUN dotnet tool install --global dotnet-ef --version 10.0.12
ENV PATH="$PATH:/root/.dotnet/tools"
