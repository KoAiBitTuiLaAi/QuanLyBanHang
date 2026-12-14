# Bai 5 - EduSubmit gRPC

Five-project .NET sample: the CalcGrpc learning exercise, a REST submission
gateway, an internal gRPC grading service, and two console clients. The grading
service stores each grade in SQLite, so history survives restarts. It does not
put submission data in browser storage.

## Requirements

- .NET 10 SDK (or a compatible SDK that targets `net10.0`).
- NuGet access on the first build to restore gRPC and SQLite packages.

## Run

Open three terminals in the repository root:

```powershell
dotnet run --project Bai5/src/Grading.GrpcService
dotnet run --project Bai5/src/Submission.GrpcApi -- --urls http://localhost:5000
dotnet run --project Bai5/src/Submission.GrpcClient
```

For the earlier calculator exercise, use two more terminals:

```powershell
dotnet run --project Bai5/src/CalcGrpcService
dotnet run --project Bai5/src/CalcGrpcClient
```

The calculator client shows four unary operations, divide-by-zero validation,
deadline and cancellation errors, and a server-streamed multiplication table.

The grading listener is HTTP/2 only; the REST gateway uses HTTP/1.1. Open
`http://localhost:5000/` for readiness and submit JSON:

```powershell
Invoke-RestMethod -Method Post -Uri http://localhost:5000/api/submissions `
  -ContentType 'application/json' `
  -Body '{"assignmentId":1,"studentId":"SV001","answerText":"gRPC dùng hợp đồng .proto để tạo client stub và server stub."}'
```

Buffered history is at `GET /api/submissions/history?studentId=SV001`.
Add `&stream=true` to receive newline-delimited JSON for future grades. The
underlying gRPC `WatchSubmissions` stream remains open until the caller cancels.
`POST /api/grading` runs the same score thresholds in the REST process and is
used only for the REST side of the protocol comparison.

The SQLite database defaults to `Bai5/data/submissions.db`. Override the path
with `SUBMISSION_DB_PATH`; override the internal endpoint using `GradingUrl` in
`appsettings.json` or the `GradingUrl` environment variable. Database files are
ignored by Git.

## Design questions

1. A remote procedure call reads like an awaited local method because generated
   client stubs serialize the request, send it over HTTP/2, and map the response
   to a typed object. It is still a network call: it can fail, time out, or be
   cancelled, so calls need deadlines.
2. A browser should call the REST edge because ordinary browser clients do not
   use native gRPC framing and generated clients. The edge validates JSON, maps
   it to protobuf, and keeps internal service locations private.
3. Protobuf is smaller here because field tags replace repeated JSON property
   names. The console compares UTF-8 JSON body bytes with the serialized
   Protobuf message plus its five-byte gRPC frame, then times 100 calls over
   localhost. HTTP headers and other transport framing are outside that size
   comparison; a single local timing is not a general performance claim.
4. Unary RPC fits one grade or one history query. Server streaming fits a live
   feed where the client needs future records without polling. `notification.proto`
   demonstrates unary send plus a server stream for notifications.
5. The gateway returns HTTP 503 when grading is unavailable or exceeds its
   three-second deadline. The grading server accepts HTTP/2 only; an HTTP/1.1
   browser cannot use the internal gRPC endpoint.

## Included exercises

- CalcGrpc: four unary calculator operations, divide-by-zero validation,
  deadline/cancellation examples, and server-streamed multiplication tables.
- BT1 `GetSubmissionHistory`: unary history query backed by SQLite.
- BT2 `WatchSubmissions`: cancellation-aware stream scoped to one student.
- BT3 console benchmark: 100 REST/gRPC calls and real request-body byte counts.
- BT4 `notification.proto`: unary send and server-streaming watch RPCs.

Two local runs with the sample answer each measured a 232-byte UTF-8 JSON body
and a 123-byte Protobuf request including the five-byte gRPC frame. Across 100
sequential localhost calls the observed ranges were 170.4–624.7 ms for REST
and 77.8–546.2 ms for gRPC. The timing spread shows why this small local sample
does not support a general speed claim. The `BENCH` student ID skips history
writes and grading logs so both scoring paths do comparable work. Run the
console again to get measurements from your machine.

## Failure checks

The console exercises a missing answer, malformed JSON, the wrong HTTP method,
and an HTTP/1.1 request to the gRPC-only port. The expected failure table:

| Action | Expected result | Why |
| --- | --- | --- |
| Stop grading service | REST submission returns 503 | Internal gRPC dependency unavailable |
| Set `GradingUrl` to a closed port | REST submission returns 503 | Channel cannot connect before deadline |
| Omit `answerText` | REST returns 400 | Request validation rejects empty content |
| Send malformed JSON | REST returns 400 | JSON body cannot be parsed |
| GET the POST route | REST returns 405 | Route only accepts POST |
| Browse port 5101 using HTTP/1.1 | Protocol failure | gRPC listener requires HTTP/2 |

The REST scenarios are also in `requests.http`, including the expected 503
when the grading process is stopped.

Scoring uses trimmed answer length: 80+ characters gives 10, 40+ gives 8,
12+ gives 6, and shorter answers give 3.

## Instructor rubric evidence

`Bai5.sln` builds all five projects. `requests.http` covers REST success,
validation, malformed JSON, wrong method, service outage, history, and
benchmark scenarios. The history contract keeps the required field numbers:
`HistoryRequest.student_id = 1`, `HistoryReply.student_id = 1`, and
`HistoryReply.records = 2`.

| Action | Prediction | Observed result | Explanation |
| --- | --- | --- | --- |
| Stop `Grading.GrpcService`, then POST a submission | The gateway should return 503 | HTTP 503 observed | The REST edge cannot reach its internal dependency. |
| Send an empty `answerText` | The request should be rejected | HTTP 400 observed | The gateway validates before creating the protobuf message. |
| GET the POST-only submission route | The request should be rejected | HTTP 405 observed | The route only maps POST. |
| Open port 5101 with an HTTP/1.1 browser request | The HTTP/2-only listener should refuse it | HTTP 400 observed | The internal grading listener accepts HTTP/2 only. |
| Divide by zero in CalcGrpc | RPC should return an argument error | `InvalidArgument` observed | The calculator validates the divisor and reports a gRPC status. |

The assignment asks for eight E1–E8 commits before opening the course
submission PR.
