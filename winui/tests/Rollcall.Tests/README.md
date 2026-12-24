# Rollcall protocol offline tests

Pure `net10.0` console project, with no NuGet dependencies. It links the real
`RollcallProtocol.cs` and `RollcallHttpClient.cs` product sources.
The local `NuGet.Config` clears package sources so restore remains offline.
HTTP tests inject handlers; no WebView, credentials, live requests or actual answers are used.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' run --project winui/tests/Rollcall.Tests/Rollcall.Tests.csproj
```

Expected summary: `RESULT: 228 passed, 0 failed` (exit code 0).

Coverage includes identifiers and normalization; active-list filtering,
strict explicit `is_expired: false`, invalid identifiers and duplicate IDs;
response HTTP/error precedence and cloned JSON lifetime; answer absent fields,
strict boolean rejection, ended markers and non-map uncertainty; QR plain and
packed forms, relative URLs, host/scheme/userinfo/fragment checks, JSON data
types, identifier matching, base36 keys (including `a`) and numbers, exact
`\u001a` escapes, packed duplicates, malformed numbers and dictionary escapes.

## Integration boundary

The WinUI service delegates parsing to this protocol and all HTTP to the single-shot client.
The suite runs 228 protocol scenarios plus 15 injected-transport scenarios. Every simulated
write (including timeout, disconnect and invalid response) must have exactly one handler call.

`DecodeResponse(status, body, answer)` classifies transport responses;
`ValidateAnswer(root)` then checks explicit answer rejection markers.
Empty successful answers are represented by nullable `null`, while JSON `null`
and any other non-map nonempty answer are `Uncertain`.
`RollcallQr.Data` contains a cloned `JsonElement` so serialization preserves the
original JSON type rather than converting objects/numbers into strings.
