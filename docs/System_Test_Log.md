# System Test Log

Date: 2026-04-03  
Environment: Windows, .NET SDK 10.0.201  
Repository: ImageRetrievalSystem

## Automated Test Command

```powershell
dotnet test ImageRetrievalSystem.sln -f net10.0 --no-build
```

## Result Summary

- Server unit tests: Passed (5/5)
- System protocol tests: Passed (1/1)
- Total: Passed (6), Failed (0), Skipped (0)

## Covered Scenarios

1. Authentication success/failure behavior
2. Server state machine legal/illegal transitions
3. Packet audit logger writes expected JSON log line
4. End-to-end protocol flow:
: login -> set READY -> request image -> chunk transfer -> reassembly checks
5. Large transfer assertion (>= 1MB)
6. Chunk sequencing and last-chunk flag assertion

## Manual Runtime Validation Checklist

1. Start server:
   - `dotnet run --project Server/Server.csproj`
2. Start web client:
   - `dotnet run --project Web/Web.csproj`
3. In browser:
   - Connect to `127.0.0.1:5051`
   - Login with `demo/demo123`
   - Set state to `READY`
   - Request a JPEG file name
4. Verify logs:
   - `logs/server_packets.log`
   - `logs/client_packets.log`
