using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Muflone.Messages;
using Muflone.Transport.Azure.Models;
using System.Text;

namespace Muflone.Transport.Azure.Consumers;

/// <summary>
/// Base class shared by all Azure Service Bus consumers.
/// It centralizes the message processing pipeline (deserialization, dispatch, complete/abandon/dead-letter)
/// leaving to the derived classes only the two points of variability:
/// how the <see cref="ServiceBusProcessor"/> is created and how the message is dispatched to the handler(s).
/// </summary>
/// <typeparam name="T">The message type handled by the consumer.</typeparam>
public abstract class ConsumerBase<T> : IConsumer, IAsyncDisposable where T : class, IMessage
{
	protected string TopicName { get; }
	protected ILogger Logger { get; }

	private readonly Persistence.ISerializer _messageSerializer;
	private readonly ServiceBusProcessor _processor;

	protected ConsumerBase(AzureServiceBusConfiguration azureServiceBusConfiguration,
		ILoggerFactory loggerFactory,
		Persistence.ISerializer? messageSerializer = null)
	{
		ArgumentNullException.ThrowIfNull(azureServiceBusConfiguration);

		TopicName = typeof(T).Name;
		Logger = loggerFactory?.CreateLogger(GetType()) ?? throw new ArgumentNullException(nameof(loggerFactory));
		_messageSerializer = messageSerializer ?? new Persistence.Serializer();

		var serviceBusClient = new ServiceBusClient(azureServiceBusConfiguration.ConnectionString);
		_processor = CreateProcessor(serviceBusClient, azureServiceBusConfiguration);
		_processor.ProcessMessageAsync += AzureMessageHandler;
		_processor.ProcessErrorAsync += ProcessErrorAsync;
	}

	/// <summary>
	/// Creates the <see cref="ServiceBusProcessor"/> and provisions the underlying entity (queue or topic) if missing.
	/// </summary>
	protected abstract ServiceBusProcessor CreateProcessor(ServiceBusClient serviceBusClient,
		AzureServiceBusConfiguration azureServiceBusConfiguration);

	/// <summary>
	/// Dispatches the deserialized message to the registered handler(s).
	/// </summary>
	public abstract Task ConsumeAsync(T message, CancellationToken cancellationToken = default);

	public async Task StartAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		await _processor.StartProcessingAsync(cancellationToken).ConfigureAwait(false);
	}

	public Task StopAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		return Task.CompletedTask;
	}

	private async Task AzureMessageHandler(ProcessMessageEventArgs args)
	{
		try
		{
			Logger.LogInformation("Received message '{MessageMessageId}'. Processing...", args.Message.MessageId);

			var message = await _messageSerializer.DeserializeAsync<T>(Encoding.UTF8.GetString(args.Message.Body.ToArray()));

			await ConsumeAsync(message!, args.CancellationToken);

			await args.CompleteMessageAsync(args.Message).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			Logger.LogError(ex, "an error has occurred while processing message '{MessageMessageId}': {ExMessage}",
				args.Message.MessageId, ex.Message);
			if (args.Message.DeliveryCount > 3)
				await args.DeadLetterMessageAsync(args.Message).ConfigureAwait(false);
			else
				await args.AbandonMessageAsync(args.Message).ConfigureAwait(false);
		}
	}

	private Task ProcessErrorAsync(ProcessErrorEventArgs arg)
	{
		Logger.LogError(arg.Exception,
			"An exception has occurred while processing message '{ArgFullyQualifiedNamespace}'",
			arg.FullyQualifiedNamespace);
		return Task.CompletedTask;
	}

	#region Dispose

	public ValueTask DisposeAsync() => ValueTask.CompletedTask;

	#endregion
}
