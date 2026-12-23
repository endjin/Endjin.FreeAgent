// <copyright file="ProjectsTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class ProjectsTests
{
    private MemoryCache cache = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private ILoggerFactory loggerFactory = null!;
    private FreeAgentClient freeAgentClient = null!;
    private Projects projects = null!;
    private HttpClient httpClient = null!;
    private TestHttpMessageHandler messageHandler = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.messageHandler);
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.loggerFactory = Substitute.For<ILoggerFactory>();

        this.freeAgentClient = new FreeAgentClient(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            this.httpClientFactory,
            this.loggerFactory);

        await TestHelper.SetupForTestingAsync(this.freeAgentClient, this.httpClientFactory);
        this.projects = new Projects(this.freeAgentClient, this.cache);
    }

    [TestMethod]
    public async Task CreateAsync_WithValidProject_ReturnsCreatedProject()
    {
        // Arrange
        Project inputProject = new()
        {
            Contact = new Uri("https://api.freeagent.com/v2/contacts/123"),
            Name = "Website Redesign",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 100.00m,
            UsesProjectInvoiceSequence = false
        };

        Project responseProject = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/456"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/123"),
            Name = "Website Redesign",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 100.00m,
            UsesProjectInvoiceSequence = false,
            CreatedAt = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };

        ProjectRoot responseRoot = new() { Project = responseProject };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.CreateAsync(inputProject);

        // Assert
        result.ShouldNotBeNull();
        result.Url.ShouldNotBeNull();
        result.Name.ShouldBe("Website Redesign");
        result.Budget.ShouldBe(100.00m);
        result.BudgetUnits.ShouldBe("Hours");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenPostRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects");
    }

    [TestMethod]
    public async Task CreateAsync_WithMonetaryBudget_CreatesSuccessfully()
    {
        // Arrange
        Project inputProject = new()
        {
            Contact = new Uri("https://api.freeagent.com/v2/contacts/789"),
            Name = "Software Development",
            Status = "Active",
            Currency = "USD",
            BudgetUnits = "Monetary",
            Budget = 50000.00m,
            UsesProjectInvoiceSequence = false,
            NormalBillingRate = 150.00m,
            BillingPeriod = "hour"
        };

        Project responseProject = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/999"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/789"),
            Name = "Software Development",
            Status = "Active",
            Currency = "USD",
            BudgetUnits = "Monetary",
            Budget = 50000.00m,
            UsesProjectInvoiceSequence = false,
            NormalBillingRate = 150.00m,
            BillingPeriod = "hour"
        };

        ProjectRoot responseRoot = new() { Project = responseProject };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.CreateAsync(inputProject);

        // Assert
        result.ShouldNotBeNull();
        result.BudgetUnits.ShouldBe("Monetary");
        result.Budget.ShouldBe(50000.00m);
        result.NormalBillingRate.ShouldBe(150.00m);

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenPostRequest();
    }

    [TestMethod]
    public async Task GetAllAsync_ReturnsAllProjects()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
                Name = "Project A",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            },
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/2"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/2"),
                Name = "Project B",
                Status = "Completed",
                Currency = "USD",
                BudgetUnits = "Hours",
                Budget = 200.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetAllAsync();

        // Assert
        result.Count().ShouldBe(2);
        result.Any(p => p.Name == "Project A").ShouldBeTrue();
        result.Any(p => p.Currency == "USD").ShouldBeTrue();

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects");
    }

    [TestMethod]
    public async Task GetAllAsync_CachesResults()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/20"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/20"),
                Name = "Cached Project",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act - Call twice
        IEnumerable<Project> result1 = await this.projects.GetAllAsync();
        IEnumerable<Project> result2 = await this.projects.GetAllAsync();

        // Assert
        result1.Count().ShouldBe(1);
        result2.Count().ShouldBe(1);

        // Mock Verification - Should only call API once due to caching
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetByIdAsync_WithValidId_ReturnsProject()
    {
        // Arrange
        Project project = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/30"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/50"),
            Name = "Specific Project",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Monetary",
            Budget = 50000.00m,
            UsesProjectInvoiceSequence = false,
            NormalBillingRate = 100.00m,
            BillingPeriod = "hour",
            CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };

        ProjectRoot responseRoot = new() { Project = project };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.GetByIdAsync("30");

        // Assert
        result.ShouldNotBeNull();
        result.Name.ShouldBe("Specific Project");
        result.Budget.ShouldBe(50000.00m);
        result.NormalBillingRate.ShouldBe(100.00m);

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects/30");
    }

    [TestMethod]
    public async Task GetByIdAsync_CachesResult()
    {
        // Arrange
        Project project = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/40"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/40"),
            Name = "Cached Single Project",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 100.00m,
            UsesProjectInvoiceSequence = false
        };

        ProjectRoot responseRoot = new() { Project = project };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act - Call twice
        Project result1 = await this.projects.GetByIdAsync("40");
        Project result2 = await this.projects.GetByIdAsync("40");

        // Assert
        result1.ShouldNotBeNull();
        result2.ShouldNotBeNull();
        result1.Name.ShouldBe("Cached Single Project");

        // Mock Verification - Should only call API once due to caching
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetByNameAsync_WithValidName_ReturnsProject()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
                Name = "Design Work",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            },
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/2"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/2"),
                Name = "Development Work",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 200.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.GetByNameAsync("Development Work");

        // Assert
        result.ShouldNotBeNull();
        result.Name.ShouldBe("Development Work");
        result.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/2"));

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
    }

    [TestMethod]
    public async Task GetByNameAsync_CaseInsensitive_ReturnsProject()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/10"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/10"),
                Name = "Mobile App Development",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act - Search with different casing
        Project result = await this.projects.GetByNameAsync("mobile app development");

        // Assert
        result.ShouldNotBeNull();
        result.Name.ShouldBe("Mobile App Development");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task UpdateAsync_WithValidProject_ReturnsUpdatedProject()
    {
        // Arrange
        Project inputProject = new()
        {
            Contact = new Uri("https://api.freeagent.com/v2/contacts/123"),
            Name = "Updated Project Name",
            Status = "Completed",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 200.00m,
            UsesProjectInvoiceSequence = false
        };

        Project responseProject = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/456"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/123"),
            Name = "Updated Project Name",
            Status = "Completed",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 200.00m,
            UsesProjectInvoiceSequence = false,
            UpdatedAt = new DateTimeOffset(2024, 3, 20, 10, 0, 0, TimeSpan.Zero)
        };

        ProjectRoot responseRoot = new() { Project = responseProject };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.UpdateAsync("456", inputProject);

        // Assert
        result.ShouldNotBeNull();
        result.Name.ShouldBe("Updated Project Name");
        result.Status.ShouldBe("Completed");
        result.Budget.ShouldBe(200.00m);

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenPutRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects/456");
    }

    [TestMethod]
    public async Task DeleteAsync_WithValidId_Succeeds()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act & Assert (should not throw)
        await this.projects.DeleteAsync("123");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenDeleteRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects/123");
    }

    [TestMethod]
    public async Task GetByContactAsync_ReturnsProjectsForContact()
    {
        // Arrange
        Uri contactUri = new("https://api.freeagent.com/v2/contacts/100");
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = contactUri,
                Name = "Project for Contact",
                Status = "Active",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetByContactAsync(contactUri);

        // Assert
        result.Count().ShouldBe(1);
        result.First().Name.ShouldBe("Project for Contact");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
    }

    [TestMethod]
    public async Task GetAllCompletedAsync_ReturnsCompletedProjects()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
                Name = "Completed Project",
                Status = "Completed",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetAllCompletedAsync();

        // Assert
        result.Count().ShouldBe(1);
        result.First().Status.ShouldBe("Completed");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects?view=completed");
    }

    [TestMethod]
    public async Task GetAllCancelledAsync_ReturnsCancelledProjects()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
                Name = "Cancelled Project",
                Status = "Cancelled",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetAllCancelledAsync();

        // Assert
        result.Count().ShouldBe(1);
        result.First().Status.ShouldBe("Cancelled");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects?view=cancelled");
    }

    [TestMethod]
    public async Task GetAllHiddenAsync_ReturnsHiddenProjects()
    {
        // Arrange
        ImmutableList<Project> projectsList = ImmutableList.Create(
            new Project
            {
                Url = new Uri("https://api.freeagent.com/v2/projects/1"),
                Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
                Name = "Hidden Project",
                Status = "Hidden",
                Currency = "GBP",
                BudgetUnits = "Hours",
                Budget = 100.00m,
                UsesProjectInvoiceSequence = false
            }
        );

        ProjectsRoot responseRoot = new() { Projects = projectsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetAllHiddenAsync();

        // Assert
        result.Count().ShouldBe(1);
        result.First().Status.ShouldBe("Hidden");

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects?view=hidden");
    }

    [TestMethod]
    public async Task GetByIdAsync_WithNewProperties_DeserializesCorrectly()
    {
        // Arrange
        Project project = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/50"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/60"),
            ContactName = "Test Client Ltd",
            Name = "Full Featured Project",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 100.00m,
            UsesProjectInvoiceSequence = false,
            IncludeUnbilledTimeInProfitability = true,
            IsDeletable = false,
            CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };

        ProjectRoot responseRoot = new() { Project = project };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Project result = await this.projects.GetByIdAsync("50");

        // Assert
        result.ShouldNotBeNull();
        result.ContactName.ShouldBe("Test Client Ltd");
        result.IncludeUnbilledTimeInProfitability.ShouldBe(true);
        result.IsDeletable.ShouldBe(false);

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects/50");
    }

    [TestMethod]
    public async Task GetAllAsync_WithSortingByUpdatedAtDescending_RequestsCorrectEndpoint()
    {
        // Arrange
        Project testProject = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/projects/1"),
            Contact = new Uri("https://api.freeagent.com/v2/contacts/1"),
            Name = "Test Project",
            Status = "Active",
            Currency = "GBP",
            BudgetUnits = "Hours",
            Budget = 100m,
            UsesProjectInvoiceSequence = false
        };
        ProjectsRoot projectsData = new() { Projects = [testProject] };
        string responseJson = JsonSerializer.Serialize(projectsData, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Project> result = await this.projects.GetAllAsync(sort: "-updated_at", nested: null);

        // Assert
        result.Count().ShouldBe(1);

        // Mock Verification
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/projects?sort=-updated_at");
    }

    [TestMethod]
    public async Task GetByIdAsync_CancelledToken_ThrowsOperationCanceledWithoutSending()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(() => this.projects.GetByIdAsync("123", cts.Token));
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task DeleteAsync_CancelledToken_ThrowsOperationCanceledWithoutSending()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(() => this.projects.DeleteAsync("123", cts.Token));
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task GetByContactAsync_RelativeUri_ThrowsArgumentExceptionAndSendsNothing()
    {
        // Arrange
        Uri relative = new("v2/resources/1", UriKind.Relative);

        // Act
        ArgumentException ex = await Should.ThrowAsync<ArgumentException>(() => this.projects.GetByContactAsync(relative));

        // Assert
        ex.ShouldNotBeOfType<ArgumentNullException>();
        ex.ParamName.ShouldBe("contactUri");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task GetActiveProjectsDetailsByDateRangeAsync_TimeslipCreatedBetweenCalls_FetchesTheReportAgain()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"timeslip\":{}}", Encoding.UTF8, "application/json")
        };
        NodaTime.DateInterval range = new(new NodaTime.LocalDate(2025, 3, 1), new NodaTime.LocalDate(2025, 3, 31));

        // Act
        await this.freeAgentClient.Projects.GetActiveProjectsDetailsByDateRangeAsync(range);
        int requestsForFirstReport = this.messageHandler.CallCount;
        await this.freeAgentClient.Projects.GetActiveProjectsDetailsByDateRangeAsync(range);
        int requestsAfterCachedReport = this.messageHandler.CallCount;
        await this.freeAgentClient.Timeslips.CreateAsync(new Timeslip { Hours = 1.0m });
        int requestsAfterCreate = this.messageHandler.CallCount;
        await this.freeAgentClient.Projects.GetActiveProjectsDetailsByDateRangeAsync(range);

        // Assert
        requestsForFirstReport.ShouldBeGreaterThan(0);
        requestsAfterCachedReport.ShouldBe(requestsForFirstReport);
        this.messageHandler.CallCount.ShouldBe(requestsAfterCreate + requestsForFirstReport);
        this.messageHandler.ReceivedRequests.Count(x => x.RequestUri!.AbsolutePath == "/v2/projects").ShouldBe(2);
    }

    [TestMethod]
    [DataRow("active")]
    [DataRow("completed")]
    [DataRow("cancelled")]
    [DataRow("hidden")]
    [DataRow("all")]
    public async Task ProjectLists_WithNestedContacts_FillTheContactAndItsUrl(string list)
    {
        // Arrange: with nested=true, FreeAgent returns the contact object in place of its URL.
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {"projects":[{"url":"https://api.freeagent.com/v2/projects/1","name":"Website","status":"Active","currency":"GBP","budget_units":"Hours",
                  "contact":{"url":"https://api.freeagent.com/v2/contacts/2","organisation_name":"Acme Ltd"}}]}
                """,
                Encoding.UTF8,
                "application/json"),
        };

        // Act
        Project project = (list switch
        {
            "active" => await this.projects.GetAllActiveAsync(null, nested: true),
            "completed" => await this.projects.GetAllCompletedAsync(null, nested: true),
            "cancelled" => await this.projects.GetAllCancelledAsync(null, nested: true),
            "hidden" => await this.projects.GetAllHiddenAsync(null, nested: true),
            _ => await this.projects.GetAllAsync(null, nested: true),
        }).ShouldHaveSingleItem();

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldContain("nested=true");
        project.Name.ShouldBe("Website");
        project.Contact.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/2"));
        project.ContactEntry.ShouldNotBeNull().OrganisationName.ShouldBe("Acme Ltd");
    }

    [TestMethod]
    public async Task GetActiveProjectsDetailsByDateRangeAsync_CalculatesRatesCostsAndWeeks()
    {
        // Arrange: project 1 has 7.5-hour days, and its contact is a person; project 2 has no hours per day.
        this.SetupReport(
            """
            {"timeslips":[
              {"url":"https://api.freeagent.com/v2/timeslips/1","user":"https://api.freeagent.com/v2/users/1","project":"https://api.freeagent.com/v2/projects/1","task":"https://api.freeagent.com/v2/tasks/1","dated_on":"2024-12-30","hours":"8.0","comment":"Hourly"},
              {"url":"https://api.freeagent.com/v2/timeslips/2","user":"https://api.freeagent.com/v2/users/1","project":"https://api.freeagent.com/v2/projects/1","task":"https://api.freeagent.com/v2/tasks/2","dated_on":"2024-12-31","hours":"3.75","comment":"Daily"},
              {"url":"https://api.freeagent.com/v2/timeslips/3","user":"https://api.freeagent.com/v2/users/9","project":"https://api.freeagent.com/v2/projects/1","task":"https://api.freeagent.com/v2/tasks/3","dated_on":"2027-01-01","hours":"2.0","comment":"Not billable"},
              {"url":"https://api.freeagent.com/v2/timeslips/4","user":"https://api.freeagent.com/v2/users/1","project":"https://api.freeagent.com/v2/projects/2","task":"https://api.freeagent.com/v2/tasks/4","dated_on":"2025-01-02","hours":"4.0"},
              {"url":"https://api.freeagent.com/v2/timeslips/5","user":"https://api.freeagent.com/v2/users/1","project":"https://api.freeagent.com/v2/projects/3","task":"https://api.freeagent.com/v2/tasks/4","dated_on":"2025-01-02","hours":"4.0"}]}
            """);
        NodaTime.DateInterval range = new(new NodaTime.LocalDate(2024, 12, 1), new NodaTime.LocalDate(2027, 1, 31));

        // Act
        var report = await this.freeAgentClient.Projects.GetActiveProjectsDetailsByDateRangeAsync(range);

        // Assert: project 3 is not active.
        report.Keys.Select(p => p.Name).ShouldBe(["Website", "Support"]);

        var website = report.Single(x => x.Key.Name == "Website").Value;
        website.Select(x => (x.DayRate, x.HourlyRate, x.Cost)).ShouldBe([(750m, 100m, 800m), (600m, 80m, 300m), (750m, 100m, 0m)]);
        website.Select(x => (x.Year, x.WeekNumber)).ShouldBe([(2025, 1), (2025, 1), (2026, 53)]);
        website.ShouldAllBe(x => x.Customer == "Ada Lovelace");
        website.Select(x => x.User).ShouldBe(["Grace Hopper", "Grace Hopper", "Unknown"]);
        website.Select(x => x.Level).ShouldBe(["Development", "Design", "Travel"]);

        var support = report.Single(x => x.Key.Name == "Support").Value.ShouldHaveSingleItem();
        (support.Customer, support.DayRate, support.HourlyRate, support.Cost).ShouldBe(("Acme Ltd", 800m, 100m, 400m));
    }

    [TestMethod]
    public async Task GetActiveProjectsDetailsByDateRangeAsync_AsksForTimeslipsOnceAndOnlyInTheRange()
    {
        // Arrange
        this.SetupReport("""{"timeslips":[]}""");

        // Act
        await this.freeAgentClient.Projects.GetActiveProjectsDetailsByDateRangeAsync(new(new NodaTime.LocalDate(2025, 3, 1), new NodaTime.LocalDate(2025, 3, 31)));

        // Assert
        string query = this.messageHandler.ReceivedRequests.Where(r => r.RequestUri!.AbsolutePath == "/v2/timeslips").ShouldHaveSingleItem().RequestUri!.Query;
        query.ShouldContain("from_date=2025-03-01");
        query.ShouldContain("to_date=2025-03-31");
        this.messageHandler.ReceivedRequests.Count(r => r.RequestUri!.AbsolutePath == "/v2/tasks").ShouldBe(1);
    }

    private void SetupReport(string timeslips)
    {
        Dictionary<string, string> bodies = new()
        {
            ["/v2/projects"] = """
                {"projects":[
                  {"url":"https://api.freeagent.com/v2/projects/1","name":"Website","contact":"https://api.freeagent.com/v2/contacts/1","status":"Active","currency":"GBP","budget_units":"Hours","hours_per_day":"7.5","billing_period":"hour"},
                  {"url":"https://api.freeagent.com/v2/projects/2","name":"Support","contact":"https://api.freeagent.com/v2/contacts/2","status":"Active","currency":"GBP","budget_units":"Hours","billing_period":"day"}]}
                """,
            ["/v2/contacts"] = """
                {"contacts":[
                  {"url":"https://api.freeagent.com/v2/contacts/1","first_name":"Ada","last_name":"Lovelace"},
                  {"url":"https://api.freeagent.com/v2/contacts/2","first_name":"Bob","last_name":"Smith","organisation_name":"Acme Ltd"}]}
                """,
            ["/v2/users"] = """{"users":[{"url":"https://api.freeagent.com/v2/users/1","first_name":"Grace","last_name":"Hopper","role":"Employee"}]}""",
            ["/v2/tasks"] = """
                {"tasks":[
                  {"url":"https://api.freeagent.com/v2/tasks/1","name":"Development","is_billable":true,"status":"Active","billing_rate":"100.0","billing_period":"hour"},
                  {"url":"https://api.freeagent.com/v2/tasks/2","name":"Design","is_billable":true,"status":"Active","billing_rate":"600.0","billing_period":"day"},
                  {"url":"https://api.freeagent.com/v2/tasks/3","name":"Travel","is_billable":false,"status":"Active","billing_rate":"100.0","billing_period":"hour"},
                  {"url":"https://api.freeagent.com/v2/tasks/4","name":"Support","is_billable":true,"status":"Active","billing_rate":"800.0"}]}
                """,
            ["/v2/timeslips"] = timeslips,
        };

        foreach ((string path, string body) in bodies)
        {
            this.messageHandler.SetupResponse(path, new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}