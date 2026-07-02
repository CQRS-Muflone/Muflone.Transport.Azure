using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Muflone.Messages.Commands;
using Muflone.Transport.Azure.Factories;
using Muflone.Transport.Azure.Models;
using System.Globalization;

namespace Muflone.Transport.Azure.Consumers;

/// <summary>
/// Base class for command consumers. A command is delivered point-to-point through a Queue.
/// </summary>
/// <typeparam name="T"></typeparam>
public abstract class CommandConsumerBase<T> : ConsumerBase<T>, ICommandConsumer<T> where T : Command
{
	protected abstract ICommandHandlerAsync<T> HandlerAsync { get; }

	protected CommandConsumerBase(AzureServiceBusConfiguration azureServiceBusConfiguration,
		ILoggerFactory loggerFactory,
		Persistence.ISerializer? messageSerializer = null)
		: base(azureServiceBusConfiguration, loggerFactory, messageSerializer)
	{
	}

	protected override ServiceBusProcessor CreateProcessor(ServiceBusClient serviceBusClient,
		AzureServiceBusConfiguration azureServiceBusConfiguration)
	{
		// Create Queue on Azure ServiceBus if missing
		ServiceBusAdministrator.CreateQueueIfNotExistAsync(new AzureQueueReferences(TopicName, "",
			azureServiceBusConfiguration.ConnectionString)).GetAwaiter().GetResult();

		return serviceBusClient.CreateProcessor(
			topicName: TopicName.ToLower(CultureInfo.InvariantCulture),
			subscriptionName: "", new ServiceBusProcessorOptions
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
			await HandlerAsync.HandleAsync((dynamic)message, cancellationToken);
		}
		catch (Exception ex)
		{
			Logger.LogError(ex,
				"An error occurred processing command {Name}. StackTrace: {ExStackTrace} - Source: {ExSource} - Message: {ExMessage}",
				typeof(T).Name, ex.StackTrace, ex.Source, ex.Message);
			throw;
		}
	}
}