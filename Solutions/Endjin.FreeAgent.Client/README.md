# Endjin.FreeAgent.Client

A comprehensive .NET client library for the [FreeAgent](https://www.freeagent.com/) accounting API, providing strongly-typed access to all FreeAgent resources.

## Features

- **Strongly-typed models** for all FreeAgent API resources
- **Modern .NET 10** implementation with C# 14 features
- **Async/await support** throughout
- **Built-in caching** for improved performance
- **OAuth2 authentication** support
- **Comprehensive resource coverage** including:
  - Invoices and Credit Notes
  - Contacts and Projects
  - Expenses and Bills
  - Bank Accounts and Transactions
  - Timeslips and Tasks
  - VAT Returns
  - Users and Company settings
  - And much more...

## Installation

Install via NuGet Package Manager:

```bash
dotnet add package Endjin.FreeAgent.Client
```

Or via Package Manager Console:

```powershell
Install-Package Endjin.FreeAgent.Client
```

## Quick Start

### Configuration

```csharp
using Endjin.FreeAgent.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

// Configure services
ServiceCollection services = new();
services.AddMemoryCache();
services.AddHttpClient();
services.AddLogging();

// Configure FreeAgent options
FreeAgentOptions options = new()
{
    ClientId = "your-client-id",
    ClientSecret = "your-client-secret",
    RefreshToken = "your-refresh-token",
    // Set to true to use the FreeAgent Sandbox environment (https://signup.sandbox.freeagent.com)
    UseSandbox = true
};

// Create client
ServiceProvider serviceProvider = services.BuildServiceProvider();
IMemoryCache cache = serviceProvider.GetRequiredService<IMemoryCache>();
IHttpClientFactory httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
ILoggerFactory loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

FreeAgentClient client = new(options, cache, httpClientFactory, loggerFactory);
await client.InitializeAndAuthorizeAsync();
```

### Basic Usage

```csharp
using Endjin.FreeAgent.Domain;

// Get all active projects
IEnumerable<Project> projects = await client.Projects.GetAllActiveAsync();

// Get all contacts
IEnumerable<Contact> contacts = await client.Contacts.GetAllAsync();

// Create an invoice
Invoice invoice = new()
{
    Contact = new Uri("https://api.freeagent.com/v2/contacts/123"),
    DatedOn = DateOnly.FromDateTime(DateTime.Now),
    PaymentTermsInDays = 30,
    InvoiceItems = new List<InvoiceItem>
    {
        new()
        {
            Description = "Consulting Services",
            ItemType = "Services",
            Quantity = 1,
            Price = 1000.00m
        }
    }
};

Invoice createdInvoice = await client.Invoices.CreateAsync(invoice);

// Get timeslips for a project
IEnumerable<Timeslip> timeslips = await client.Timeslips.GetByProjectUrlAsync("https://api.freeagent.com/v2/projects/456");
```

## Advanced Features

### Interactive OAuth2 Login

The easiest way to get your initial access and refresh tokens is to use the interactive login helper:

```csharp
using Endjin.FreeAgent.Client.OAuth2;
using Microsoft.Extensions.Logging;

// Configure OAuth2 options (only need ClientId and ClientSecret)
OAuth2Options options = new()
{
    ClientId = "your-client-id",
    ClientSecret = "your-client-secret",
    UsePkce = true
};

// Create HTTP client and logger
using var httpClient = new HttpClient();
using var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
var logger = loggerFactory.CreateLogger<InteractiveLoginHelper>();

// Create and use the interactive login helper
var loginHelper = new InteractiveLoginHelper(options, httpClient, logger)
{
    // Interactive login never writes to the console unless UserMessage is set.
    UserMessage = Console.WriteLine
};
InteractiveLoginResult result = await loginHelper.LoginAsync(redirectPort: 5000);

// Persist the token in your application's secure store, not in logs or console output.
await SaveRefreshTokenAsync(result.RefreshToken, CancellationToken.None);
```

The `LoginAsync` method will:
1. Start a local HTTP listener
2. Open your browser to the FreeAgent authorization page with a CSRF `state` parameter
3. Wait for the `GET /callback` request and verify `state` (other paths get 404; other methods on `/callback` get 405)
4. Exchange the authorization code for tokens
5. Return both access and refresh tokens

To persist refresh tokens rotated by FreeAgent, set `OnRefreshTokenRotated` on `FreeAgentOptions` or `OAuth2Options`, or pass `onRefreshTokenRotated` to `FreeAgentClient.CreateInteractive`. When a token refresh fails, the client throws `FreeAgentTokenRefreshException` (deriving from `InvalidOperationException`), whose `IsRefreshTokenRejected` property distinguishes a rejected refresh token from transient failures such as timeouts, network errors or 5xx responses. Interactive clients fall back to browser login only when `IsRefreshTokenRejected` is `true`.

### Updating

To change some values of a resource, pass the resource that you fetched and the changed copy to `UpdateAsync`:

```csharp
Project project = await client.Projects.GetByIdAsync("123");
await client.Projects.UpdateAsync("123", project, project with { Name = "New name", EndsOn = null });
```

This sends only the name, and a null that clears the end date. The overload that takes one resource sends every value that is not null. It cannot clear a value, and it also sends values that FreeAgent calculated, such as `native_gross_value` of an expense, which stops FreeAgent from calculating them again.

To delete an item from a list, such as `InvoiceItems`, set `Destroy` to `true` on the item and keep it in the list.

### Caching

The client caches reads in the `IMemoryCache` you give it. Most resource classes keep a read for 5 minutes (Expenses keeps some reads for 30 minutes). Some data is kept longer, such as categories (30 minutes), reports (30 minutes) and tax rates (24 hours). A read is never kept longer than that, however often it is read, so changes made in FreeAgent itself appear after at most that time. Treat the objects that you get as read-only: other callers can get the same ones from the cache.

```csharp
// Cache is automatically used for GET operations
IEnumerable<Project> projects1 = await client.Projects.GetAllAsync(); // Fetches from API
IEnumerable<Project> projects2 = await client.Projects.GetAllAsync(); // Returns cached result
```

Every write (a create, update, delete or action such as marking an invoice as sent) expires everything the client has cached, apart from reference data that no write can change (CIS bands and EC MOSS VAT rates). FreeAgent's resources are joined in many ways: an invoice changes its contact's account balance, which a project embeds; renaming a contact changes the contact name on every invoice; an invoice marks the timeslips, expenses and bills it includes as billed. Expiring everything means no such join can serve stale data, at the cost of refetching other resources after each write. The write expires the cache when its request completes, even if the request fails, because the server may have carried out a write that ended in an error. A read that was in flight during the write does not cache its result. 

Clients for different accounts, or for the sandbox and production, can use the same `IMemoryCache`: each reads only its own tokens and data. Clients share cached data, and expire it for each other when they write, only if they certainly use the same account: they were created with the same API address, client ID and refresh token, or with the same `IAuthenticationProvider` instance. Clients with separate caches do not affect each other.

A get-by-id whose response has no record throws, and the result is not cached, so the next call sends a new request.

### Paging and request values

- **Every list method follows all pages.** FreeAgent returns lists in pages linked by a `Link: <...>; rel="next"` header. Every method that returns a collection requests each page and returns all items. A next link that points back to a page already requested for the list (a fragment, which is never sent, does not make it a different page), or a list longer than `ClientBase.MaximumPageCount` (10,000) pages, throws `InvalidOperationException` instead of requesting pages for ever. A relative next link is resolved against the page it came from, and a link is followed only to the API's own scheme, host and port. A link whose `anchor` parameter names a resource other than the page requested describes that resource, so it is ignored.
- **Lists ask for 100 items per page.** FreeAgent returns 25 items per page unless the request sends `per_page`, and allows at most 100 (`ClientBase.MaximumPerPage`). Since 2.1.0, the first request of every list method sends `per_page=100`, unless its URI already has a `per_page` parameter, so a long list needs a quarter of the requests it did and is less likely to reach FreeAgent's limit of 120 requests a minute. Next links are followed exactly as FreeAgent sends them; they keep the `per_page` of the request.
- **Reading one page at a time.** `Expenses`, `BankTransactions`, `BankTransactionExplanations`, `Bills`, `Invoices` and `Timeslips` have a `GetPageAsync` method. It takes a one-based `page` (after the required `bankAccountUri` for `BankTransactions`) and a `perPage` from 1 to 100 (other values throw `ArgumentOutOfRangeException`), then the same filters as the class's `GetAllAsync`, and sends exactly one request. It returns a `FreeAgentPage<T>` with the `Items`, the `Page` and `PerPage` requested, the `TotalCount` of the whole list from FreeAgent's `X-Total-Count` header (`null` if the header is missing or not a whole number), and `HasNextPage`, which is `true` when the response has a `rel="next"` link; the link is never followed. Page results are not cached. `Bills.GetPageAsync` and `Invoices.GetPageAsync` also take an optional `contact` or `project`, the parameter that `GetAllByContactAsync` and `GetAllByProjectAsync` send; giving both throws `ArgumentException`. To read any other list a page at a time, call `ClientBase.ExecutePageRequestAsync<TRoot, T>` with the list's URI.
- **Reading a long list as a stream.** The same six classes have a `GetAllAsyncEnumerable` method, which returns `IAsyncEnumerable<T>` and takes the filters of the class's `GetPageAsync`. It requests a page only when the enumeration reaches it, so stopping early sends no more requests, and only one page is held in memory. Argument errors are thrown when the method is called, and request errors during the enumeration; the items already yielded stay yielded. The results are not cached. To stream the pages of any other list, call `ClientBase.ExecuteRequestAndFollowLinksAsyncEnumerable<TRoot>` with the list's URI.
- **Missing records are not cached.** A get-by-id whose response has no record throws, and the next call sends a new request.
- **Missing collections.** Every method that returns a list returns an empty collection, never `null`, when the response has no list or a `null` one. The nested item collections `Bill.BillItems`, `CreditNote.CreditNoteItems`, `Estimate.EstimateItems`, `Invoice.InvoiceItems`, `JournalSet.JournalEntries` and `RecurringInvoice.InvoiceItems` are never `null`: an item array that is missing or `null` is read as empty. Most other collection properties of the domain types, including 23 on the response root types such as `CapitalAssetsRoot.CapitalAssets`, are nullable and are `null` when the response leaves them out. The list properties of the root types that the list methods read (such as `ContactsRoot.Contacts`), `PayrollYearRoot.Periods` and `Payments`, and `Project.TimeslipEntries` are never `null`; `SelfAssessmentReturn.Payments` and `VatReturn.Payments` are required.
- **Cancellation.** Every public async method takes a `CancellationToken`, except `Contacts.GetAllAsync()`, which has no parameters; to cancel it, call `Contacts.GetAllAsync("active", cancellationToken: token)`.
- **Empty item arrays are not sent.** An empty `bill_items`, `credit_note_items`, `estimate_items`, `invoice_items` or `journal_entries` is left out of a create or update, so an update made from a record read without its items does not send an empty array. To remove an item, send it with `Destroy` (`_destroy`) set; for estimate items, use `EstimateItems.DeleteAsync`.
- **Dates and timestamps are culture-invariant.** Dates are sent as Gregorian `yyyy-MM-dd` and timestamps (such as `updatedSince`) as UTC `yyyy-MM-ddTHH:mm:ss.fffZ`, whatever the current culture. `Tasks.GetAllAsync` sends its `updatedSince` filter as the UTC date (`yyyy-MM-dd`).
- **Uri filters must be absolute.** A Uri filter (such as a contact, project or user) is percent-encoded. A relative Uri, or one with a query string or fragment, throws `ArgumentException` before any request is sent.

`CisBands`, `EstimateItems`, `EstimateSettings` and `PayrollProfiles` are available as properties of `FreeAgentClient`.

A custom `IAuthenticationProvider` may call the `FreeAgentClient` it provides tokens for, for example from a callback that runs when it refreshes a token, provided the token request that the call makes returns without calling the client again. The call throws `InvalidOperationException`, instead of waiting for ever, in three cases: it is made while the client is initializing, because the client holds its initialization lock while it waits for the provider; it gets a 401 while the call that the provider is serving is refreshing the token after a 401, because the client holds its token-refresh lock; or the token request that it makes calls the client again, which would never end. Work that the provider starts, and that calls the client after the provider has returned, is not affected. For example, a callback that the provider runs when the refresh token is rotated can call the same client, except during the client's first initialization, or when the callback's own request gets a 401 while the client is refreshing the token after a 401; both throw `InvalidOperationException`. The check sees only calls made in the provider's own async flow; a provider that waits for its own lock, or for work started outside its token request, while that work calls the client, still waits for ever.

### Error Handling

When the FreeAgent API returns an error status, the client throws `FreeAgentApiException`. It derives from `HttpRequestException` and carries `StatusCode`, the parsed `Errors` from the response body (for example validation messages), the raw `ResponseBody` (up to 64 KB), the `Method` and `RequestUri` of the failed request, and `RetryAfter` from the `Retry-After` header.

```csharp
try
{
    Invoice invoice = await client.Invoices.GetByIdAsync("invalid-id");
}
catch (FreeAgentApiException ex)
{
    // The API rejected the request.
    Console.WriteLine($"Status Code: {ex.StatusCode}");
    foreach (string error in ex.Errors)
    {
        Console.WriteLine($"API Error: {error}");
    }
}
catch (HttpRequestException ex)
{
    // A network failure: no response was received.
    Console.WriteLine($"Network Error: {ex.Message}");
}
```

Each request authenticates itself and, after a 401, refreshes the access token once and tries again. Retries use exponential backoff and happen only when they are safe: GET and HEAD on 5xx, 429, 408 and network failures; PUT and DELETE on 5xx and 429; POST on 429 only. Action endpoints (`/transitions/...`, `mark_as_...`, `send_email`, `duplicate`, `direct_debit` and timeslip timers) change state each time, so they retry on 429 only, whatever their method. Other 4xx responses are not retried. A retry waits at least as long as the `Retry-After` header asks; if it asks for more than 60 seconds, the client throws `FreeAgentApiException` at once, with `RetryAfter` set, instead of retrying. Cancelling the `CancellationToken` stops the wait; if that stops a retry, the client always throws `OperationCanceledException`, with the failure as its `InnerException` when the failure has already been received (a cancellation while a request is in flight may have none). Pagination links are followed only to the API's own scheme, host and port; a next link that repeats a page, or more than 10,000 pages, throws `InvalidOperationException`.

## Requirements

- .NET 10.0 or later
- FreeAgent API credentials (Client Id and Client Secret)
- Active FreeAgent account
- For first-time setup, you can use interactive login to obtain a refresh token

## Documentation

For complete API documentation, visit the [FreeAgent API Documentation](https://dev.freeagent.com/).

## Contributing

We welcome contributions! Please feel free to submit issues and pull requests.

## License

This project is licensed under the Apache License 2.0 - see the [LICENSE](LICENSE) file for details.

## Support

For support, please contact Endjin Limited or raise an issue on our GitHub repository.

---

Copyright (c) Endjin Limited. All rights reserved.