using System.IO.Pipes;
using LightningDB;
using Microsoft.Win32.SafeHandles;

namespace SharpMUSH.Database.Lightning.Store;

public sealed partial class LightningStore
{
	/// <summary>
	/// Streams a consistent, uncompacted image of the environment into <paramref name="consume"/>: LMDB's own copy
	/// routine, which writes the file page for page as of the read transaction it opens, sent through a pipe
	/// rather than to a file, so nothing is written to disk on its behalf. Writes continue while it runs, as they do
	/// for <see cref="CopyTo"/>.
	/// </summary>
	/// <remarks>
	/// The copy runs on a thread of its own, because the gate's read lock is held by the thread that takes it, and
	/// that thread spends the copy blocked on the pipe until <paramref name="consume"/> reads. If the consumer stops
	/// early, closing the pipe ends the copy with a broken-pipe error, which is then not the failure reported.
	/// </remarks>
	public async Task ReadImageAsync(Func<Stream, CancellationToken, Task> consume, CancellationToken cancellationToken = default)
	{
		using var pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
		var copy = Task.Factory.StartNew(() =>
		{
			try
			{
				EnterNative();
				try
				{
					using var sink = new FileStream(new SafeFileHandle(pipe.ClientSafePipeHandle.DangerousGetHandle(), ownsHandle: false),
						FileAccess.Write, bufferSize: 1);
					var code = _env.CopyToStream(sink, compact: false);
					if (code != MDBResultCode.Success) throw LightningStoreException.From(code, "copy");
				}
				finally
				{
					_gate.ExitReadLock();
				}
			}
			finally
			{
				// The reader sees the end of the image only once this end of the pipe is closed.
				pipe.DisposeLocalCopyOfClientHandle();
			}
		}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

		try
		{
			await consume(pipe, cancellationToken);
		}
		catch
		{
			pipe.Dispose();
			try
			{
				await copy;
			}
			catch (Exception ex) when (ex is LightningStoreException or IOException)
			{
				// The copy failed because the consumer stopped reading; the consumer's failure is the one to report.
			}

			throw;
		}

		await copy;
	}

	/// <summary>Bytes per page of the environment.</summary>
	public int PageSize
	{
		get
		{
			EnterNative();
			try
			{
				return (int)_env.EnvironmentStats.PageSize;
			}
			finally
			{
				_gate.ExitReadLock();
			}
		}
	}
}
