// <copyright file="RetryAfterAwareStrategy.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Corvus.Retry;
using Corvus.Retry.Strategies;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Wraps a retry strategy so that a retry never comes sooner than the server's <c>Retry-After</c> header asks.
/// </summary>
/// <remarks>
/// The inner strategy decides whether to retry and how long to wait. If the failure is a
/// <see cref="FreeAgentApiException"/> with a <see cref="FreeAgentApiException.RetryAfter"/> value that
/// is longer than the inner strategy's delay, that value is used instead.
/// </remarks>
internal sealed class RetryAfterAwareStrategy : IRetryStrategy
{
    private readonly IRetryStrategy inner;

    /// <summary>
    /// Initializes a new instance of the <see cref="RetryAfterAwareStrategy"/> class.
    /// </summary>
    /// <param name="inner">The strategy to wrap.</param>
    public RetryAfterAwareStrategy(IRetryStrategy inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        this.inner = inner;
    }

    /// <inheritdoc/>
    public event EventHandler<RetryEventArgs> Retrying
    {
        add => this.inner.Retrying += value;
        remove => this.inner.Retrying -= value;
    }

    /// <inheritdoc/>
    public AggregateException Exception => this.inner.Exception;

    /// <inheritdoc/>
    public bool CanRetry => this.inner.CanRetry;

    /// <inheritdoc/>
    public TimeSpan PrepareToRetry(Exception lastException)
    {
        TimeSpan delay = this.inner.PrepareToRetry(lastException);

        if (lastException is FreeAgentApiException { RetryAfter: TimeSpan retryAfter } && retryAfter > delay)
        {
            return retryAfter;
        }

        return delay;
    }

    /// <inheritdoc/>
    public void OnRetrying(RetryEventArgs eventArgs) => this.inner.OnRetrying(eventArgs);
}
