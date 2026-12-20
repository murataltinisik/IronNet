<!-- Generated from the source by scripts/build-skill.py. -->
# API by package

Public interfaces (with their members) and the registration methods (`Add…`, `Use…`, `Map…`,
`Apply…`) of each package, with their XML summaries. Most interfaces live in IronNet.Core and are
implemented by the package of the same area. Inject the interface; never the implementation.

| File | Interfaces |
|---|---|
| `IronNet.AI.md` | IAiAssistant, IVectorStore, ISemanticIndex |
| `IronNet.Authentication.md` | IExternalLoginService, IExternalLoginStore, IPasskeyService, IPasskeyStore |
| `IronNet.BackgroundJobs.md` | IBackgroundJobStore |
| `IronNet.BackgroundJobs.Hangfire.md` | registration only |
| `IronNet.Behaviors.md` | registration only |
| `IronNet.Caching.Memory.md` | registration only |
| `IronNet.Caching.Redis.md` | registration only |
| `IronNet.Core.md` | IAuditLogWriter, IAuditableRequest, ISubscriptions, IQuotas, IUsageCounter, ISubscriptionOwner, IAuditable, IConcurrencyAware, ISoftDelete, IRequestPreconditions, IDomainEvent, IHasDomainEvents, IIntegrationEvent, IMessageBus, IFeatureFlags, IFeatureFlagManager, IImpersonationAuditSink, IApiKeyContext, IAsyncRepository, IBlindIndexer, ICacheService, ICommand, ICookieService, ICurrentUserService, IDbConnectionChecker, IEncryptionService, IGeoLocationService, IHashService, IHoneypotTrapHandler, IHttpHeaderService, IIdempotentRequest, IIpService, IJwtService, ILocalizationService, IMailService, IMaintenanceModeService, IPermissionVersionService, IRandomStringService, IRecaptchaService, ISlugGenerator, ISshService, IStorageService, ITemplatedMailService, ITotpService, ITwoFactorService, IUnitOfWork, IUserAgentService, IBackgroundJob, IBackgroundJobHandler, IBackgroundJobQueue, IDistributedLock, ILockHandle, ISmsSender, IPushSender, IExchangeRateProvider, IExchangeRates, ITenantEntity, ITenantContext, IValidatedOptions, IPagedRequest, ICursorPagedRequest, IFilterableRequest, IRecaptchaRequest, ISaga, ISagaRunner, ISearchIndex, IBruteForceProtectedRequest, ISessionService, IRuntimeSettings, ISshSession, IFileScanner, IHasState |
| `IronNet.Data.md` | ISubscriptionObserver, IComments, IAttachments, IActivityFeed, ITenantDbContext, IPersonalDataService, IWorkflowService |
| `IronNet.DataExchange.md` | IDataExporter, IDataImporter |
| `IronNet.EInvoice.md` | IEDespatchProvider, IEDespatchService, IEInvoiceProvider, IEInvoiceService, IESmmProvider, IESmmService, IInvoiceNumberSequence |
| `IronNet.EInvoice.Integrators.md` | registration only |
| `IronNet.GeoLocation.md` | registration only |
| `IronNet.Http.md` | registration only |
| `IronNet.Imaging.md` | IImageProcessor |
| `IronNet.Jwt.md` | IImpersonationService |
| `IronNet.Localization.md` | registration only |
| `IronNet.Mail.Smtp.md` | registration only |
| `IronNet.Mail.Templates.md` | registration only |
| `IronNet.Messaging.md` | registration only |
| `IronNet.Messaging.AzureServiceBus.md` | registration only |
| `IronNet.Messaging.RabbitMq.md` | registration only |
| `IronNet.Middleware.md` | registration only |
| `IronNet.MultiTenancy.md` | ITenantValidator |
| `IronNet.Notifications.md` | INotificationService, INotificationStore, INotificationRecipientResolver, INotificationChannel, INotificationRealtime, IPushTokenCleanup |
| `IronNet.OpenApi.md` | registration only |
| `IronNet.Payments.md` | IPaymentGateway, IPaymentGateways, ISubscriptionGateway |
| `IronNet.Recaptcha.md` | registration only |
| `IronNet.Reports.md` | IReportAccess, IReportService |
| `IronNet.Search.md` | registration only |
| `IronNet.Secrets.AzureKeyVault.md` | registration only |
| `IronNet.Secrets.Vault.md` | registration only |
| `IronNet.Security.md` | registration only |
| `IronNet.Shipping.md` | ICargoProvider, ICargoProviders |
| `IronNet.Ssh.md` | registration only |
| `IronNet.Storage.md` | registration only |
| `IronNet.Storage.Azure.md` | registration only |
| `IronNet.Storage.S3.md` | registration only |
| `IronNet.Telemetry.md` | registration only |
| `IronNet.Turkiye.md` | IIdentityVerifier |
| `IronNet.Utilities.md` | registration only |
| `IronNet.Versioning.md` | registration only |
| `IronNet.Web.md` | registration only |
| `IronNet.Webhooks.md` | IWebhookSender |
