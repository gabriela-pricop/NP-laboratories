# Laboratory Work 4 — A Message Broker (C# / .NET 10)

A message broker written from scratch: publishers send messages to a topic, the broker queues
them and a background task delivers each one, in order, to every subscriber of that topic.
Publishers and subscribers only ever talk to the broker.

* **Part 1 — HTTP**: the broker is an `HttpListener` from the standard library (no web framework),
  with a JSON REST API and one answer per subscriber that stays open (NDJSON).
* **Part 2 — gRPC**: the same broker behind a Protocol Buffers contract, with a server stream
  per subscriber.

Both parts share `MessageBroker.Core`: the topics, the ids, the queue, the background delivery,
the disk and the tokens live there, so the two parts behave identically.

## Layout

```
Part1-Http.sln                       Core + the three HTTP programs
Part2-Grpc.sln                       Core + the contract + the three gRPC programs
config/tokens.json                   publisher tokens (Task 3)
src/MessageBroker.Core/              the broker itself, with no transport in it
src/MessageBroker.Contracts/         broker.proto and the code generated from it
src/MessageBroker.Http.Broker/       broker-http      (HttpListener)
src/MessageBroker.Http.Publisher/    publisher-http
src/MessageBroker.Http.Subscriber/   subscriber-http
src/MessageBroker.Grpc.Broker/       broker-grpc      (Grpc.AspNetCore)
src/MessageBroker.Grpc.Publisher/    publisher-grpc
src/MessageBroker.Grpc.Subscriber/   subscriber-grpc
```

## Build

Needs the .NET 10 SDK (`dotnet --version` → 10.x).

```bash
dotnet build Part1-Http.sln
dotnet build Part2-Grpc.sln
```

## Part 1: run

Three terminals (or three computers — then replace `localhost` with the broker's IP address):

```bash
# 1. the broker
dotnet run --project src/MessageBroker.Http.Broker -- --prefix http://+:8080/

# 2. a subscriber
dotnet run --project src/MessageBroker.Http.Subscriber -- http://localhost:8080 grades

# 3. a publisher: every line you type is published
dotnet run --project src/MessageBroker.Http.Publisher -- http://localhost:8080 grades teacher
```

The subscriber prints:

```
[grades] teacher: Lab 3 grades are online
```

On Windows, `http://+:8080/` needs a reservation; without it the broker falls back to
`localhost` only and says so. To accept clients from other computers, either run the terminal
as administrator or reserve the prefix once:

```
netsh http add urlacl url=http://+:8080/ user=Everyone
```

### The HTTP API

| Request                          | What it does                    | Answer         |
|----------------------------------|---------------------------------|----------------|
| `POST /topics/{topic}/messages`  | queues a message                | `202 Accepted` |
| `GET  /topics/{topic}/stream`    | new messages, as they arrive    | `200 OK`       |
| `GET  /topics`                   | the topics, and their sizes     | `200 OK`       |

```bash
curl -i -X POST http://localhost:8080/topics/grades/messages \
     -H 'Content-Type: application/json' \
     -d '{"sender":"teacher","body":"Lab 3 grades are online"}'

curl -N http://localhost:8080/topics/grades/stream     # stays open
curl    http://localhost:8080/topics
```

### Task 3: tokens

```bash
dotnet run --project src/MessageBroker.Http.Broker -- --tokens config/tokens.json
dotnet run --project src/MessageBroker.Http.Publisher -- http://localhost:8080 grades teacher --token t-teacher
```

`config/tokens.json` gives each token a publisher name and the topics it may use (`*` = all):

```json
[ { "token": "t-teacher", "name": "teacher", "topics": ["grades", "news"] } ]
```

* no token / unknown token → `401 Unauthorized` + `WWW-Authenticate: Bearer`
* good token, wrong topic  → `403 Forbidden`

## Part 2: run

```bash
dotnet run --project src/MessageBroker.Grpc.Broker -- --port 7070
dotnet run --project src/MessageBroker.Grpc.Subscriber -- http://localhost:7070 grades
dotnet run --project src/MessageBroker.Grpc.Publisher -- http://localhost:7070 grades teacher --token t-teacher
```

gRPC runs over HTTP/2 without TLS (h2c), so the clients use `http://` addresses.
Statuses in the place of HTTP codes: `Unauthenticated` (401), `PermissionDenied` (403),
`InvalidArgument` (400).

## Options

```
broker-http   --prefix http://+:8080/  --data data  --tokens config/tokens.json
              --log broker-http.log    --heartbeat 15
broker-grpc   --port 7070  [--local]   --data data  --tokens config/tokens.json
              --log broker-grpc.log
```

## Task 2: restarts

The messages are kept in `data/<topic>.json`. A save writes `data/<topic>.json.tmp` first,
flushes it to the disk, and then replaces the old file with one atomic rename — a broker killed
in the middle of a write leaves either the whole old file or the whole new one. After a restart
the ids go on where they stopped.

Show it: publish three messages, stop the broker with Ctrl+C, start it again, publish once more —
the new message gets id 4.

## The log

Every request and every delivery, on the console and in the log file:

```
2026-12-04 15:02:11.431 +02:00 | REQUEST   | 127.0.0.1:51812 | POST /topics/grades/messages | topic=grades | id=17 | 202 Accepted (publisher teacher)
2026-12-04 15:02:11.433 +02:00 | DELIVERY  | sub#1 127.0.0.1:51790 | deliver | topic=grades | id=17 | delivered
2026-12-04 15:02:19.004 +02:00 | REQUEST   | 127.0.0.1:51833 | POST /topics/secret/messages | topic=secret | id=- | 403 Forbidden: publisher 'Ana' may not publish to 'secret'
```

## What was allowed, and what was used

* Part 1 uses only `HttpListener` / `HttpClient` from the standard library. No ASP.NET Core,
  no other web framework.
* Part 2 uses `Grpc.AspNetCore` (server), `Grpc.Net.Client` (clients), `Grpc.Tools` and
  `Google.Protobuf` — the gRPC stack the lab names.
* No existing broker and no messaging library: no RabbitMQ, Kafka, Redis, NATS, MassTransit,
  SignalR. The queue is a `System.Threading.Channels.Channel`, part of the base class library.
