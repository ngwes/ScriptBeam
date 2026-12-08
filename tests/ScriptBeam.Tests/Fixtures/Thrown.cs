using Xunit.Sdk;

namespace ScriptBeam.Tests.Fixtures;

internal sealed record ThrownInfo(string TypeName, string Message, string StackTrace);

internal static class Thrown
{
    // Runs act, catches what it throws, and returns only strings, so the exception object does not outlive the call.
    // Fails the test if nothing is thrown. A failed assertion inside act propagates and fails the test.
    public static async Task<ThrownInfo> CaptureAsync(Func<Task> act)
    {
        try
        {
            await act();
        }
        catch (Exception exception) when (exception is not XunitException)
        {
            return new ThrownInfo(exception.GetType().FullName!, exception.Message, exception.StackTrace ?? "");
        }

        throw new XunitException("Expected an exception, but nothing was thrown.");
    }
}
