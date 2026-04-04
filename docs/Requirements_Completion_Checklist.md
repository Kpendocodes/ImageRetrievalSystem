# Image Retrieval System - Requirements Completion Checklist

Last updated: 2026-04-03

## System Requirements (Project Requirements PDF)

| Requirement | Status | Evidence |
|---|---|---|
| REQ-SYS-001: Minimum 2 applications (client + server) | Done | `Web/` and `Server/` projects in solution |
| REQ-SYS-010: OOP implementation | Done | C# class-based design across both projects |
| REQ-SYS-020: Predefined packet structure | Done | Binary packet header/tail in `Server/PacketHandler.cs` |
| REQ-SYS-030: At least one dynamic element in packet | Done | Variable-length payload bytes in packet body |
| REQ-SYS-040: Different user interfaces | Done | Web UI for client (`Web/wwwroot/*`) and console UI for server (`Server/Program.cs`) |
| REQ-SYS-050: Log TX/RX packets to file | Done | `logs/server_packets.log` and `logs/client_packets.log` via `PacketAuditLogger` |
| REQ-SYS-060: Server operational state machine | Done | `Server/StateMachine.cs` (`IDLE`, `AUTHENTICATED`, `READY`, `SENDING_IMAGE`) |
| REQ-SYS-070: Command initiates large transfer (JPEG >= 1MB) | Done | `REQUEST_IMAGE` flow + server filter for `.jpg/.jpeg` >= 1MB |
| REQ-SYS-080: Authentication required before commands | Done | Token validation before `SET_STATE` and `REQUEST_IMAGE` in `Server/TCPListener.cs` |

## SDD Core Flow Coverage

| SDD Flow/Component | Status | Evidence |
|---|---|---|
| LOGIN -> LOGIN_ACK | Done | `AuthRequest/AuthResponse` in server/client protocol flow |
| SET_STATE(READY) -> STATE_ACK | Done | `SetStateRequest/SetStateResponse` |
| REQUEST_IMAGE -> IMAGE_CHUNK(n) -> TRANSFER_COMPLETE | Done | `RequestImage`, `ImageStart`, `ImageChunk`, `ImageComplete` |
| Chunked transfer and reconstruction | Done | `Server/ImageSender.cs` + `Web/TcpProtocolClient.cs` |
| Sequence handling | Done | Packet header `SequenceNumber` + client sequence checks |
| Last-chunk marker | Done | Packet `Flags` with `LastChunk` |
| Integrity field | Done | Packet checksum verification in `PacketHandler.ReceiveAsync` |
| Packet logging with timestamp/direction/type/size | Done | JSON-lines packet logs on both client and server |

## Testing Coverage

| Testing Requirement | Status | Evidence |
|---|---|---|
| Unit tests | Done | `tests/Server.Tests` |
| System-level tests | Done | `tests/System.Tests/ProtocolFlowTests.cs` |
| Test execution log | Done | `docs/System_Test_Log.md` |
| Usability test set | Done | `docs/Usability_Test_Cases.md` |
