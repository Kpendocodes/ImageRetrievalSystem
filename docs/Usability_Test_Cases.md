# Usability Test Cases (Client UI)

Date: 2026-04-03

## UT-01: Connection Input Clarity
- Goal: Verify host/port controls are understandable.
- Steps:
  1. Open client UI.
  2. Locate host and port fields.
  3. Enter valid values and click Connect.
- Expected:
  - Connection status updates to connected.
  - Activity log records connection success.

## UT-02: Authentication Feedback
- Goal: Verify login success/failure messages are clear.
- Steps:
  1. Enter invalid credentials and click Login.
  2. Enter valid credentials and click Login.
- Expected:
  - Invalid credentials show an error message.
  - Valid credentials show success and authenticated status.

## UT-03: State Command Discoverability
- Goal: Verify state-change command is understandable.
- Steps:
  1. Login successfully.
  2. Use state dropdown and click Set State.
- Expected:
  - Current state display updates.
  - Activity log records command and result.

## UT-04: Image Request Workflow
- Goal: Verify image request is straightforward.
- Steps:
  1. Set state to READY.
  2. Request an image by name (or leave blank for first match).
- Expected:
  - Received image is displayed.
  - Transfer metadata (bytes, >=1MB indicator) is shown.

## UT-05: Error Handling and Recovery
- Goal: Verify recovery from invalid operation.
- Steps:
  1. Try requesting image before login or before READY state.
  2. Follow proper flow and retry.
- Expected:
  - Clear error message appears for invalid sequence.
  - User can recover by following valid flow.

## UT-06: Session Termination
- Goal: Verify disconnect behavior.
- Steps:
  1. Click Disconnect.
  2. Check status panel and activity log.
- Expected:
  - Connected/authenticated values reset.
  - Activity log records disconnect event.
