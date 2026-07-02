using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Muflone.Messages;
using Muflone.Transport.Azure.Factories;
using Muflone.Transport.Azure.Models;
using System.Globalization;
using System.Text;

namespace Muflone.Transport.Azure.Consumers;

/// <summary>
/// Azure Service Bus implementation of <see cref="MessageSubscriberBase{TChannel}"/>.
/// It allows to register command/event handlers directly, without the need to wrap them in a Consumer.
/// The <see cref="Consumers"/> are still available for backward compatibility.
/// </summary>
public sealed class AzureServiceBusSubscriber : MessageSubscriberBase<ServiceBusProcessor>
{
	private readonly ServiceBusClient _serviceBusClient;
	private readonly AzureServiceBusConfiguration _configuration;
	private readonly ILogger _logger;

	public AzureServiceBusSubscriber(
		ServiceBusClient serviceBusClient,
		AzureServiceBusConfiguration configuration,
		ILoggerFactory loggerFactory,
		IServiceProvider serviceProvider)
		: base(loggerFactory, serviceProvider)
	{
		_serviceBusClient = serviceBusClient ?? throw new ArgumentNullException(nameof(serviceBusClient));
		_configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
		_logger = loggerFactory.CreateLogger<AzureServiceBusSubscriber>();
	}

	protected override async Task InitChannelAsync(HandlerSubscription<ServiceBusProcessor> handlerSubscription)
	{
		var entityName = handlerSubscription.EventTypeName.ToLower(CultureInfo.InvariantCulture);

		var processorOptions = new ServiceBusProcessorOptions
		{
			AutoCompleteMessages = false,
			MaxConcurrentCalls = _configuration.MaxConcurrentCalls
		};

		ServiceBusProcessor processor;
		if (handlerSubscription.IsCommandHandler)
		{
			// Commands are delivered point-to-point through a Queue
			await ServiceBusAdministrator.CreateQueueIfNotExistAsync(
				new AzureQueueReferences(handlerSubscription.EventTypeName, string.Empty, _configuration.ConnectionString))
				.ConfigureAwait(false);

			processor = _serviceBusClient.CreateProcessor(entityName, processorOptions);
		}
		else
		{
			// Domain and Integration events are published to a Topic and consumed through a per-client subscription
			if (string.IsNullOrWhiteSpace(_configuration.ClientId))
				throw new ArgumentNullException(nameof(_configuration.ClientId));

			await ServiceBusAdministrator
				.CreateTopicIfNotExistAsync(_configuration with { TopicName = handlerSubscription.EventTypeName })
				.ConfigureAwait(false);

			processor = _serviceBusClient.CreateProcessor(entityName,
				$"{_configuration.ClientId}-subscription", processorOptions);
		}

		handlerSubscription.Channel = processor;
	}

	protected override async Task InitSubscriptionAsync(HandlerSubscription<ServiceBusProcessor> handlerSubscription)
	{
		var processor = handlerSubscription.Channel!;

		processor.ProcessMessageAsync += args => OnMessageReceivedAsync(handlerSubscription, args);
		processor.ProcessErrorAsync += ProcessErrorAsync;

		await processor.StartProcessingAsync().ConfigureAwait(false);

		_logger.LogInformation("Initialized subscription for '{EventTypeName}' on entity '{EntityName}'.",
			handlerSubscription.EventTypeName, processor.EntityPath);
	}

	protected override async Task StopChannelAsync(HandlerSubscription<ServiceBusProcessor> handlerSubscription)
	{
		var processor = handlerSubscription.Channel;
		if (processor is null)
			return;

		await processor.StopProcessingAsync().ConfigureAwait(false);
		await processor.DisposeAsync().ConfigureAwait(false);
		handlerSubscription.Channel = null;
	}

	private async Task OnMessageReceivedAsync(HandlerSubscription<ServiceBusProcessor> handlerSubscription,
		ProcessMessageEventArgs args)
	{
		try
		{
			_logger.LogInformation("Received message '{MessageId}'. Processing...", args.Message.MessageId);

			var body = Encoding.UTF8.GetString(args.Message.Body.ToArray());
			await handlerSubscription.MessageAsync(body, args.CancellationToken).ConfigureAwait(false);

			await args.CompleteMessageAsync(args.Message).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "an error has occurred while processing message '{MessageId}': {Message}",
				args.Message.MessageId, ex.Message);
			if (args.Message.DeliveryCount > 3)
				await args.DeadLetterMessageAsync(args.Message).ConfigureAwait(false);
			else
				await args.AbandonMessageAsync(args.Message).ConfigureAwait(false);
		}
	}

	private Task ProcessErrorAsync(ProcessErrorEventArgs arg)
	{
		_logger.LogError(arg.Exception,
			"An exception has occurred while processing message '{FullyQualifiedNamespace}'",
			arg.FullyQualifiedNamespace);
		return Task.CompletedTask;
	}
}
