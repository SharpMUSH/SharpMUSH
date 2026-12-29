namespace SharpMUSH.Messaging.Abstractions;

/// <summary>
/// Thrown by <see cref="IMessageBus"/> when a message is larger than the broker or its stream accepts. Nothing was
/// sent, and sending the same message again fails the same way.
/// </summary>
public sealed class MessageTooLargeException(string message, Exception innerException) : Exception(message, innerException);
