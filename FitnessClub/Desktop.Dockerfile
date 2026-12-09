FROM mcr.microsoft.com/dotnet/sdk:9.0 AS source
WORKDIR /src
COPY FitnessClub.Contracts/ FitnessClub.Contracts/

FROM source AS client
COPY FitnessClub.Desktop/ FitnessClub.Desktop/
RUN dotnet publish FitnessClub.Desktop/FitnessClub.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o /desktop

FROM source AS server
COPY FitnessClub.Persistence/ FitnessClub.Persistence/
COPY FitnessClub.CustomerModule/ FitnessClub.CustomerModule/
COPY FitnessClub.MembershipModule/ FitnessClub.MembershipModule/
COPY FitnessClub.VisitModule/ FitnessClub.VisitModule/
COPY FitnessClub.WorkoutModule/ FitnessClub.WorkoutModule/
COPY FitnessClub.Api/ FitnessClub.Api/
RUN dotnet publish FitnessClub.Api/FitnessClub.Api.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o /server

FROM scratch AS launchers
COPY --from=client /desktop/ /Windows-Client/
COPY --from=server /server/ /Windows-Server/
