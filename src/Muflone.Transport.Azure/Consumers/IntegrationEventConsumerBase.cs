using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Muflone.Messages.Events;
using Muflone.Transport.Azure.Factories;
using Muflone.Transport.Azure.Models;
using System.Globalization;

namespace Muflone.Transport.Azure.Consumers;

/// <summary>
/// Base class for integration event consumers. Integration events are published to a Topic and consumed
/// through a per-client subscription (pub/sub). Supports multiple handlers per event.
/// </summary>
/// <typeparam name="T"></typeparam>
public abstract class IntegrationEventConsumerBase<T> : ConsumerBase<T>, IIntegrationEventConsumer<T> where T : IntegrationEvent
{
	protected abstract IEnumerable<IIntegrationEventHandlerAsync<T>> HandlersAsync { get; }

	protected IntegrationEventConsumerBase(AzureServiceBusConfiguration azureServiceBusConfiguration,
		ILoggerFactory loggerFactory,
		Persistence.ISerializer? messageSerializer = null)
		: base(azureServiceBusConfiguration, loggerFactory, messageSerializer)
	{
	}

	protected override ServiceBusProcessor CreateProcessor(ServiceBusClient serviceBusClient,
		AzureServiceBusConfiguration azureServiceBusConfiguration)
	{
		if (string.IsNullOrWhiteSpace(azureServiceBusConfiguration.ClientId))
			throw new ArgumentNullException(nameof(azureServiceBusConfiguration.ClientId));

		// Create Topic on Azure ServiceBus if missing
		ServiceBusAdministrator
			.CreateTopicIfNotExistAsync(azureServiceBusConfiguration with { TopicName = TopicName })
			.GetAwaiter().GetResult();

		return serviceBusClient.CreateProcessor(
			topicName: TopicName.ToLower(CultureInfo.InvariantCulture),
			subscriptionName: $"{azureServiceBusConfiguration.ClientId}-subscription", new ServiceBusProcessorOptions
			{
				AutoCompleteMessages = false,
				MaxConcurrentCalls = azureServiceBusConfiguration.MaxConcurrentCalls
			});
	}

	public override async Task ConsumeAsync(T message, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ArgumentNullException.ThrowIfNull(message);

		try
		{
			foreach (var handlerAsync in HandlersAsync)
			{
				await handlerAsync.HandleAsync((dynamic)message, cancellationToken);
			}
		}
		catch (Exception ex)
		{
			Logger.LogError(ex,
				"An error occurred processing integrationEvent {TopicName}. StackTrace: {ExStackTrace} - Source: {ExSource} - Message: {ExMessage}",
				TopicName, ex.StackTrace, ex.Source, ex.Message);
			throw;
		}
	}
}