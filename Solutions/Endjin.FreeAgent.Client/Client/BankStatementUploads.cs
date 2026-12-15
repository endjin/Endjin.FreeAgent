// <copyright file="BankStatementUploads.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.IO;
using System.Text;
using System.Net.Http.Json;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides functionality for uploading bank statements to the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This class handles the upload of bank statement files in various formats (OFX, QIF, CSV)
/// to automatically import bank transactions into FreeAgent. The uploaded statements are
/// parsed by the FreeAgent API and converted into bank transactions that can be explained
/// and categorized.
/// </para>
/// <para>
/// The class supports multiple input methods:
/// <list type="bullet">
/// <item><description>Base64-encoded string data</description></item>
/// <item><description>File system paths</description></item>
/// <item><description>Byte arrays</description></item>
/// <item><description>Streams</description></item>
/// <item><description>CSV content as strings</description></item>
/// </list>
/// </para>
/// <para>
/// Uploading a statement, whether it succeeds or fails, expires everything cached for the resources that
/// writes can change, bank transactions, bank accounts, explanations and reports included, so later
/// queries fetch the imported transactions.
/// </para>
/// </remarks>
/// <seealso cref="BankTransactions"/>
/// <seealso cref="BankTransactionExplanations"/>
public class BankStatementUploads
{
    private readonly FreeAgentClient client;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="BankStatementUploads"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent client instance for API communication.</param>
    /// <param name="cache">The memory cache for managing cached bank transaction data.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="cache"/> is null.</exception>
    public BankStatementUploads(FreeAgentClient client, IMemoryCache cache)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheGeneration = this.client.GetCacheGeneration<BankStatementUploads>(cache ?? throw new ArgumentNullException(nameof(cache)));
    }

    /// <summary>
    /// Uploads a bank statement file to the FreeAgent API in OFX, QIF, or CSV format.
    /// </summary>
    /// <param name="bankAccountUrl">The URL of the bank account to associate the statement with.</param>
    /// <param name="statementData">The statement file content as a base64-encoded string.</param>
    /// <param name="fileType">The file type: "ofx", "qif", or "csv" (case-insensitive).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the import summary with details about imported transactions.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="statementData"/> is null, empty, or whitespace, or when <paramref name="fileType"/> is not one of the supported formats.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized or the upload fails.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request cannot be sent, for example because of a network failure.</exception>
    /// <remarks>
    /// This method posts the statement to the FreeAgent API endpoint /v2/bank_transactions/statement.
    /// The statement data should be base64-encoded before passing it to this method. Once the upload
    /// completes, whether it succeeds or fails, all cached resource data that writes can change is expired,
    /// so later queries fetch fresh data.
    /// The API will parse the statement and create bank transaction records that can then be explained using
    /// the <see cref="BankTransactionExplanations"/> API.
    /// </remarks>
    public async Task<BankStatementUploadResponse> UploadStatementAsync(Uri bankAccountUrl, string statementData, string fileType, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(statementData))
        {
            throw new ArgumentException("Statement data cannot be empty", nameof(statementData));
        }

        string normalizedFileType = fileType.ToLowerInvariant();
        if (normalizedFileType is not "ofx" and not "qif" and not "csv")
        {
            throw new ArgumentException("File type must be 'ofx', 'qif', or 'csv'", nameof(fileType));
        }

        BankStatementUpload upload = new()
        {
            BankAccount = bankAccountUrl,
            Statement = statementData,
            FileType = normalizedFileType
        };

        BankStatementUploadRoot root = new() { Statement = upload };
        string json = JsonSerializer.Serialize(root, SharedJsonOptions.Instance);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.client.PostAsync(
            new Uri(this.client.ApiBaseUrl, "/v2/bank_transactions/statement"),
            () => new StringContent(json, Encoding.UTF8, "application/json"),
            cancellationToken)).ConfigureAwait(false);

        BankStatementUploadResponseRoot? result = await response.Content.ReadFromJsonAsync<BankStatementUploadResponseRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.ImportSummary ?? throw new InvalidOperationException("Failed to upload bank statement");
    }

    /// <summary>
    /// Uploads a bank statement from a file path on the local file system.
    /// </summary>
    /// <param name="bankAccountUrl">The URL of the bank account to associate the statement with.</param>
    /// <param name="filePath">The full path to the statement file. Must have an .ofx, .qif, or .csv extension.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the import summary with details about imported transactions.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the file specified by <paramref name="filePath"/> does not exist.</exception>
    /// <exception cref="ArgumentException">Thrown when the file does not have a supported extension (.ofx, .qif, or .csv).</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized or the upload fails.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request cannot be sent, for example because of a network failure.</exception>
    /// <remarks>
    /// This method reads the file content, converts it to a base64-encoded string, and calls
    /// <see cref="UploadStatementAsync"/> to perform the upload. The file type is automatically
    /// determined from the file extension.
    /// </remarks>
    public async Task<BankStatementUploadResponse> UploadStatementFromFileAsync(Uri bankAccountUrl, string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Statement file not found", filePath);
        }

        string extension = Path.GetExtension(filePath).ToLowerInvariant().TrimStart('.');
        if (extension is not "ofx" and not "qif" and not "csv")
        {
            throw new ArgumentException("File must have .ofx, .qif, or .csv extension", nameof(filePath));
        }

        byte[] fileBytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        string base64Content = Convert.ToBase64String(fileBytes);

        return await UploadStatementAsync(bankAccountUrl, base64Content, extension, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a bank statement from a byte array.
    /// </summary>
    /// <param name="bankAccountUrl">The URL of the bank account to associate the statement with.</param>
    /// <param name="statementBytes">The statement file content as a byte array.</param>
    /// <param name="fileType">The file type: "ofx", "qif", or "csv" (case-insensitive).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the import summary with details about imported transactions.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="statementBytes"/> is null or empty, or when <paramref name="fileType"/> is not one of the supported formats.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized or the upload fails.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request cannot be sent, for example because of a network failure.</exception>
    /// <remarks>
    /// This method converts the byte array to a base64-encoded string and calls
    /// <see cref="UploadStatementAsync"/> to perform the upload. This is useful when you have
    /// statement data in memory or received from a network source.
    /// </remarks>
    public async Task<BankStatementUploadResponse> UploadStatementFromBytesAsync(Uri bankAccountUrl, byte[] statementBytes, string fileType, CancellationToken cancellationToken = default)
    {
        if (statementBytes == null || statementBytes.Length == 0)
        {
            throw new ArgumentException("Statement bytes cannot be empty", nameof(statementBytes));
        }

        string base64Content = Convert.ToBase64String(statementBytes);
        return await UploadStatementAsync(bankAccountUrl, base64Content, fileType, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a bank statement from a stream.
    /// </summary>
    /// <param name="bankAccountUrl">The URL of the bank account to associate the statement with.</param>
    /// <param name="statementStream">The statement file content as a readable stream.</param>
    /// <param name="fileType">The file type: "ofx", "qif", or "csv" (case-insensitive).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the import summary with details about imported transactions.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="statementStream"/> is null or not readable, or when <paramref name="fileType"/> is not one of the supported formats.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized or the upload fails.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request cannot be sent, for example because of a network failure.</exception>
    /// <remarks>
    /// This method reads the stream into memory, converts it to a byte array, and calls
    /// <see cref="UploadStatementFromBytesAsync"/> to perform the upload. This is useful when
    /// working with file uploads from web forms or other streaming sources.
    /// </remarks>
    public async Task<BankStatementUploadResponse> UploadStatementFromStreamAsync(Uri bankAccountUrl, Stream statementStream, string fileType, CancellationToken cancellationToken = default)
    {
        if (statementStream == null || !statementStream.CanRead)
        {
            throw new ArgumentException("Statement stream must be readable", nameof(statementStream));
        }

        using MemoryStream memoryStream = new();
        await statementStream.CopyToAsync(memoryStream, cancellationToken).ConfigureAwait(false);
        byte[] bytes = memoryStream.ToArray();

        return await UploadStatementFromBytesAsync(bankAccountUrl, bytes, fileType, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a CSV bank statement from string content.
    /// </summary>
    /// <param name="bankAccountUrl">The URL of the bank account to associate the statement with.</param>
    /// <param name="csvContent">The CSV content as a string with transaction data.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the import summary with details about imported transactions.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="csvContent"/> is null, empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized or the upload fails.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request cannot be sent, for example because of a network failure.</exception>
    /// <remarks>
    /// This convenience method is specifically for CSV format statements. It converts the string
    /// content to UTF-8 bytes, encodes it as base64, and calls <see cref="UploadStatementAsync"/>
    /// with the file type set to "csv". This is useful when you're generating CSV content
    /// programmatically or have received it as text.
    /// </remarks>
    public async Task<BankStatementUploadResponse> UploadCsvStatementAsync(Uri bankAccountUrl, string csvContent, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            throw new ArgumentException("CSV content cannot be empty", nameof(csvContent));
        }

        byte[] bytes = Encoding.UTF8.GetBytes(csvContent);
        string base64Content = Convert.ToBase64String(bytes);

        return await UploadStatementAsync(bankAccountUrl, base64Content, "csv", cancellationToken).ConfigureAwait(false);
    }
}
