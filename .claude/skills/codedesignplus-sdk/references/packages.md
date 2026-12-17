# CodeDesignPlus.Net.Sdk — Full package reference

For each package: **purpose → Options (section + properties) → key interfaces/abstractions → registration method**.

---

## CodeDesignPlus.Net.Core

Foundation layer. Provides domain-event infrastructure, microservice metadata, startup hooks.

**Options** — `CoreOptions`, section `"Core"`
- `Id` (Guid)
- `Business` (string, required)
- `AppName` (string, required)
- `TypeEntryPoint` (string)
- `Version` (string)
- `Description` (string)
- `Contact` (Contact: `Name`, `Email`)
- `PathBase` (string)
- `ApiDocumentationBaseUrl` (string)

**Interfaces / abstractions**
- `IDomainEventResolver` — resolves `IDomainEvent` types by `EventKey` attribute.
- `IEventContext` — ambient context for events produced during a request.
- `IStartup` — implement to run initialization after DI build (auto-discovered).
- `IDomainEvent`, `IAggregateRoot<TKey>`, `IEntity<TKey>`, `AggregateRoot<TKey>`, `Entity<TKey>` — DDD base types.

**Register:** `services.AddCore(configuration)` — must be called before any other `Add{X}`.

---

## CodeDesignPlus.Net.Exceptions

Custom exception hierarchy for domain/application/infrastructure errors.

**Options** — none.
**Classes:** `CodeDesignPlusException`, plus specialized per-layer exceptions.
**Register:** not applicable (pure library).

---

## CodeDesignPlus.Net.ValueObjects

DDD value objects, immutable, validated on construction.

**Classes:** `Money`, `Currency` (ISO 4217), `Location`.
**Register:** not applicable.

---

## CodeDesignPlus.Net.Serializers

JSON serialization with domain-event–aware contract resolver.

**Classes:** `EventContractResolver`, `JsonSerializer` helpers, `SerializersException`.
**Register:** consumed implicitly by PubSub / EventStore.

---

## CodeDesignPlus.Net.Criteria

Dynamic filter + sort DSL that compiles to `Expression<Func<T,bool>>`.

**Classes:** `Tokenizer`, `Parser`, `Evaluator`, `CriteriaExtensions`.
**Use:** `IQueryable<T>.Matching(criteria)` / `.OrderingBy(criteria)`.

---

## CodeDesignPlus.Net.Generator

Roslyn source generators — generate DTOs from domain models.
**Register:** added as `Analyzer` reference in `.csproj`.

---

## CodeDesignPlus.Net.EFCore

EF Core repository abstractions.

**Options** — `EFCoreOptions`, section `"EFCore"`
- `Enable` (bool, default `true`)
- `RegisterRepositories` (bool, default `true`) — auto-scans assembly for `IRepositoryBase<T>` implementations.

**Interfaces / abstractions**
- `IRepositoryBase<TEntity>` — `GetAsync`, `AddAsync`, `UpdateAsync`, `DeleteAsync`, `MatchingAsync` (Criteria-aware).
- `IOperationBase<TEntity, TKey>` — `CreateAsync`, `UpdateAsync`, `DeleteAsync`.
- `OperationBase<TUser, TEntity, TKey>` — abstract base with audit field assignment (`CreatedBy`, `UpdatedBy`, `CreatedAt`, `IsActive`).

**Register:** `services.AddEFCore<TDbContext>(configuration)`.

---

## CodeDesignPlus.Net.Mongo

MongoDB repository abstractions.

**Options** — `MongoOptions`, section `"Mongo"`
- `Enable` (bool)
- `RegisterHealthCheck` (bool, default `true`)
- `ConnectionString` (string, required)
- `Database` (string, required)
- `SslProtocols` (`SslProtocols`, default `Tls12|Tls13`)
- `RegisterAutomaticRepositories` (bool, default `true`)
- `Diagnostic` (`MongoDiagnosticOptions`: `Enable` (default `false`) turns on the driver's own tracing (source `MongoDB.Driver`, set on `MongoClientSettings.TracingOptions`); `EnableCommandText` (default `false`) adds `db.query.text` up to `CommandTextMaxLength` (1024) chars — it carries filter values, so personal data)

**Interfaces / abstractions**
- `IRepositoryBase` / `IRepositoryBase<TEntity, TKey>`
- `ICreateOperation<TEntity>`, `IUpdateOperation<TEntity>`, `IDeleteOperation<TEntity>`
- `IOperationBase<TEntity, TKey>`, `OperationBase<TUser, TEntity, TKey>` — parallel API to EFCore base.

**Register:** `services.AddMongo(configuration)`.

---

## CodeDesignPlus.Net.Cache

Abstract caching contract.

**Options** — none (lives in provider package).
**Interfaces:** `ICacheManager` — `GetAsync<T>`, `SetAsync<T>`, `ExistsAsync`, `RemoveAsync`, `ClearAsync`.
**Register:** provider-specific (see Redis.Cache).

---

## CodeDesignPlus.Net.Redis

Redis connection management (supports multiple named instances).

**Options** — `RedisOptions`, section `"Redis"`
- `RegisterHealthCheck` (bool, default `true`)
- `Instances` (`Dictionary<string, Instance>`): per-instance `ConnectionString`, `Password`, `Certificate`, `PasswordCertificate`.

**Interfaces**
- `IRedis` — exposes `IConnectionMultiplexer`, `IDatabase`, `ISubscriber`.
- `IRedisFactory` — `Create(string instanceName)` returns an `IRedis`.

**Register:** `services.AddRedis(configuration)`.

---

## CodeDesignPlus.Net.Redis.Cache

`ICacheManager` backed by Redis.

**Options** — `Redis.CacheOptions`, section `"Redis.Cache"` (TTL, key prefix, default instance).
**Register:** `services.AddCache(configuration)` (requires `AddRedis`).

---

## CodeDesignPlus.Net.PubSub

Publisher/subscriber contract with a transactional-style outbox: `IPubSub` writes each event to the micro's `Outbox` collection and a background dispatcher sends it (pendings/245).

**Options** — `PubSubOptions`, section `"PubSub"`
- `PublishTimeoutSeconds` (uint, 1–300, default `30`) — own deadline to enqueue (or to send without outbox); the caller's token is NOT used, so a client that disconnects after saving does not lose the event.
- `Outbox` (`OutboxOptions`) — `Enable` (default `true`), `PollingIntervalSeconds` (5), `LeaseSeconds` (120), `MaxAttempts` (20), `InitialRetryDelaySeconds` (5, doubles per failure), `MaxRetryDelaySeconds` (600), `SentRetentionDays` (7, TTL on `SentAt`). Needs an `IOutboxStore` (registered by `AddMongo`) and an `IOutboxTransport` (registered by `AddServiceBus`); without either, events are published directly. Exhausted messages stay with `Status: "Failed"` and log `Outbox message exhausted: …` at Error level. A failure the transport marks `OutboxSendFailure.Permanent` (Service Bus: body over 262,144 bytes or not fitting alone in a batch) goes to `Failed` at the first attempt with the same log. The in-memory `UseQueue`/`IEventQueue` was removed.
- `EnableDiagnostic` (bool, default `false`)
- `RegisterAutomaticHandlers` (bool, default `true`) — auto-register every `IEventHandler<T>` in loaded assemblies.

**Interfaces**
- `IPublisher` — `PublishAsync(IDomainEvent, CancellationToken)`.
- `ISubscriber` — `SubscribeAsync<TEvent, THandler>()`.
- `IEventHandler<TEvent>` — implement `HandleAsync(TEvent, CancellationToken)` in consumers.

**Register:** `services.AddPubSub(configuration)` + one transport below.

---

## CodeDesignPlus.Net.Kafka

Kafka transport for `IPublisher`/`ISubscriber`.

**Options** — `KafkaOptions : PubSubOptions`, section `"Kafka"`
- `Enable` (bool)
- `BootstrapServers` (string, required)
- `Acks` (`Acks`, default `All`)
- `BatchSize` (int)
- `LingerMs` (int)
- `CompressionType` (default `Snappy`)
- `SecurityProtocol` (default `Plaintext`)
- `MaxAttempts` (int, default `60`)
- Plus any SASL/SSL fields forwarded to `Confluent.Kafka`.

**Interfaces:** `IProducer`, `IConsumer` (wrappers around Confluent).
**Register:** `services.AddKafka(configuration)`.

---

## CodeDesignPlus.Net.RabbitMQ

RabbitMQ transport with dead-letter exchange support.

**Options** — `RabbitMQOptions`, section `"RabbitMQ"`
- `Enable`, `Host`, `Port` (default `5672`), `UserName`, `Password`, `VirtualHost`
- `RetryInterval`, `MaxRetry`, `QueueArguments`, exchange/queue naming conventions.

**Interfaces**
- `IRabbitConnection` — shared `IConnection`.
- `IChannelProvider` — pooled `IModel` channels for publishers/consumers.
- `IRabbitPubSubService` — publish + subscribe with DLX routing.

**Register:** `services.AddRabbitMQ(configuration)`.

---

## CodeDesignPlus.Net.ServiceBus

Azure Service Bus transport for `IPublisher`/`ISubscriber`, over topics and subscriptions.

**Options** — `ServiceBusOptions : PubSubOptions`, section `"ServiceBus"`
- `Enable` (bool)
- `FullyQualifiedNamespace` (string) — required unless a `ConnectionString` is given; used with `DefaultAzureCredential`.
- `ConnectionString` (string) — local development and the emulator only; wins over the namespace.
- `ManagementConnectionString` (string) — emulator only, which serves the management plane on a separate port.
- `AutoProvisionEntities` (bool, default `true`) — needs the `Azure Service Bus Data Owner` role.
- `MaxRetry` (int, default `10`), `RetryIntervalMs` (default `2000`), `MaxRetryIntervalMs` (default `60000`)
- `MaxConcurrentCalls` (default `4`), `PrefetchCount` (default `0`)
- `LockDurationSeconds` (default `300`), `MaxAutoLockRenewalMinutes` (default `10`)
- `MessageTimeToLiveHours` (default `48`), `RegisterHealthCheck` (default `true`)

**Interfaces**
- `IServiceBusPubSub` — marker over `IMessage`.
- `IServiceBusClientProvider` — cached `ServiceBusSender` per topic and `ServiceBusProcessor` per subscription.
- `ISubscriptionNameResolver` — turns the handler's `QueueNameAttribute` into a subscription name of at most 50 characters.
- `IEntityProvisioner` — creates topics and subscriptions on demand.

**Naming:** the topic is the `EventKey` verbatim (up to 260 chars). The subscription is `{appName}.{action}`, and when that exceeds 50 characters it becomes the first 41 characters plus a hyphen and 8 hexadecimal characters of the SHA-256 of the full logical queue name.

**Retries:** exponential backoff with jitter, awaited in process while the message lock is renewed. A `CodeDesignPlusException` is treated as a business error and dead-lettered on the first delivery; anything else is retried up to `MaxRetry` and then dead-lettered.

**Register:** `services.AddServiceBus<TAssembly>(configuration)`.

---

## CodeDesignPlus.Net.Redis.PubSub

Redis pub/sub transport.

**Options** — `RedisPubSubOptions`, section `"Redis.PubSub"` (`Enable`, instance name).
**Interfaces:** `IRedisPubSubService`, `IEventHandler<T>` (from PubSub).
**Register:** `services.AddRedisPubSub(configuration)`.

---

## CodeDesignPlus.Net.Event.Sourcing

Core event-sourcing primitives (stream naming, snapshot cadence).

**Options** — `EventSourcingOptions`, section `"EventSourcing"`
- `MainName` (string, default `"aggregate"`)
- `SnapshotSuffix` (string, default `"snapshot"`)
- `FrequencySnapshot` (int, 1–500, default `20`)

**Interfaces:** `IEventSourcing` — `AppendEventAsync`, `LoadEventsAsync`, `SaveSnapshotAsync`, `LoadSnapshotAsync`.
**Register:** `services.AddEventSourcing(configuration)`.

---

## CodeDesignPlus.Net.EventStore

EventStoreDB implementation of `IEventSourcing`.

**Options** — `EventStoreOptions : EventSourcingOptions`, section `"EventStore"`
- `Servers` (`Dictionary<string, Server>`) — each `Server` has `ConnectionString`, `User`, `Password`.

**Interfaces**
- `IEventStore` : `IEventSourcing` — EventStore-specific query APIs.
- `IEventStoreConnection` — wraps EventStore client.
- `IEventStoreFactory` — creates connections per server key.

**Register:** `services.AddEventStore(configuration)`.

---

## CodeDesignPlus.Net.EventStore.PubSub

Bridges EventStore subscriptions into `IPublisher`/`ISubscriber`.

**Options** — `EventStorePubSubOptions`, section `"EventStore.PubSub"`.
**Register:** `services.AddEventStorePubSub(configuration)`.

---

## CodeDesignPlus.Net.Security

JWT auth + RBAC + tenant awareness.

**Options** — `SecurityOptions`, section `"Security"`
- `Authority` (string), `ClientId` (string)
- `IncludeErrorDetails`, `RequireHttpsMetadata`
- `ValidateAudience`, `ValidateIssuer`, `ValidateLifetime`
- `ValidIssuer` (string, required), `ValidIssuers` (List<string>)
- `ValidAudiences` (IEnumerable<string>, required)
- `Applications` (string[]) — allowed client apps
- `CertificatePath`, `CertificatePassword`
- `EnableTenantContext` (bool)
- `ValidateLicense` (bool) — off by default; with it, the license middleware applies grace and read-only (Kappali pendings/737)
- `GraceDays` (int, 0-365, default 15) — days after `ExpirationDate` that everything still works; then read-only (only GET/HEAD/OPTIONS, writes get 403 `error_code` 9402 `LicenseExpired`)
- `LicenseExemptPaths` (string[]) — path prefixes never blocked (renewal, payment, webhooks), by whole segments, case-insensitive
- `LicenseExemptTenants` (Guid[]) — tenants never blocked (the platform one). gRPC calls and requests without tenant are never blocked either
- Response headers (`LicenseHeaders`): `X-License-Status: grace|read-only`, `X-License-Grace-Ends: <ISO-8601 UTC>` (grace only). CORS must list them in `Access-Control-Expose-Headers`
- `ITenant.GetLicenseStanding(graceDays)` / `LicenseStanding.Evaluate(expiration, now, graceDays)` — the single place that decides Active/Grace/ReadOnly
- `ValidateRbac` (bool), `ServerRbac` (Uri), `RefreshRbacInterval` (ushort)

**Interfaces**
- `IUserContext` — scoped access to `IdUser`, `Name`, `Email`, `Tenant`, `Roles`, `Claims`.
- `ISecurityService` — token + RBAC validation utilities.

**Register:** `services.AddSecurity(configuration)` — also wires `AddAuthentication("Bearer")` + JWT bearer defaults.

---

## CodeDesignPlus.Net.Observability

OpenTelemetry metrics + traces.

**Options** — `ObservabilityOptions`, section `"Observability"`
- `Enable` (bool)
- `ServerOtel` (Uri) — OTLP endpoint.
- `Metrics` (`Metrics`: `Enable`, `AspNetCore`, `HttpClient`, `Runtime`, `Process`).
- `Trace` (`Trace`: `Enable`, `AspNetCore`, `CodeDesignPlusSdk`, `Redis`, `Kafka`, `SqlClient`, `GrpcClient`). `CodeDesignPlusSdk` listens to `CodeDesignPlus.Net.PubSub` and `MongoDB.Driver`. `TelemetryNoiseFilterProcessor` drops orphan Redis commands, Mongo spans whose in-process ancestors are only Mongo spans ending without a parent (outbox polling, background services, health checks) and OTLP export calls.

**Register:** `services.AddObservability(configuration)`.

---

## CodeDesignPlus.Net.Logger

Serilog + OTel log exporter.

**Options** — `LoggerOptions`, section `"Logger"`
- `Enable` (bool)
- `OTelEndpoint` (string, URL)
- `Level` (string, e.g. `Information`, `Debug`)
- `BatchSizeLimit` (int, 1–1000, default 200): log events per OTLP batch; keeps a burst of exceptions under the gRPC receiver limit

**Register:** `services.AddLogger(configuration)` (or `builder.Host.UseLogger()` for early-stage logging).

---

## CodeDesignPlus.Net.Vault

HashiCorp Vault integration — KV, Transit, and config provider.

**Options** — `VaultOptions`, section `"Vault"`
- `Enable` (bool)
- `Token` (string) — Token auth
- `Address` (Uri, required)
- `RoleId`, `SecretId` — AppRole auth
- `Solution` (string, required), `AppName` (string, required) — path prefix
- `KeyVault`, `Mongo`, `RabbitMQ`, `Kubernetes`, `Transit` — per-engine sub-options
- `TypeAuth` (computed: `Token` / `AppRole` / `Kubernetes` / `None`)

**Interfaces**
- `IVaultClient` — low-level Vault operations.
- `IVaultTransit` — encrypt/decrypt via Transit engine.
- `IVaultConfigurationProvider` — layer Vault KV into `IConfiguration`.

**Register:**
- Configuration: `builder.Configuration.AddVault(...)` during host build.
- Services: `services.AddVault(configuration)`.

---

## CodeDesignPlus.Net.File.Storage

Abstract file storage with multiple providers.

**Options** — `FileStorageOptions`, section `"FileStorage"`
- `AzureBlob` (`AzureBlobOptions`: `Enable`, `ConnectionString`, `ContainerName`, `UsePasswordLess`)
- `AzureFile` (`AzureFileOptions`: similar)
- `Local` (`LocalOptions`: `Enable`, `Path`)
- `UriDownload` (Uri, required)

**Interfaces:** `IFileStorageService` — `UploadAsync`, `DownloadAsync`, `DeleteAsync`, `ExistsAsync`; provider-specific services behind it.
**Register:** `services.AddFileStorage(configuration)`.

---

## CodeDesignPlus.Net.gRpc.Clients

Typed gRPC clients (country, currency, …) with caching.

**Options** — `GrpcClientsOptions`, section `"gRpcClients"` — per-client endpoint + credentials.
**Interfaces:** `IGrpcClientFactory`, `ICountryGrpc`, `ICurrencyGrpc`.
**Register:** `services.AddGrpcClients(configuration)` (adds memory cache for currency/country lookups).

---

## CodeDesignPlus.Net.Microservice.Commons

Cross-cutting patterns for REST + gRPC microservices: MediatR + FluentValidation pipeline behaviors, error response mapping, health-check wiring, gRPC interceptors.
**Register:** per-pattern extension methods (`AddRestCommons`, `AddGrpcCommons`, etc.).

---

## CodeDesignPlus.Net.xUnit

Integration-test fixtures wrapping Docker containers.

**Fixtures available:** SQL Server, MongoDB, Kafka, RabbitMQ, Vault, Redis (with/without PFX).
**Telemetry:** in-memory OTel exporters for traces/logs/metrics verification.

---

## CodeDesignPlus.Net.xUnit.Microservice

Test scaffolding for microservice integration tests.

**Classes**
- `ServerBase<TProgram>` / `Server<TProgram>` — WebApplicationFactory wrapper.
- `ServerCompose` — spins up Docker Compose dependencies.
- `InMemoryLoggerProvider` — asserts on log output.
- `GrpcChannel` helpers for typed gRPC test clients.
- `CommandAttribute<TAssemblyScan>` — xUnit data attribute that enumerates CQRS commands.
