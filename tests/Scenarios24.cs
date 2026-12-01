using Isola.Services;

namespace Isola.Tests;

/// <summary>Feedback's attached log carries the computer's details.</summary>
public static partial class Scenarios
{
    [Scenario("feedback's attached log starts with the computer's details, kept whole and redacted like the log; a long log loses its oldest lines instead")]
    public static void FeedbackCarriesComputerDetails()
    {
        string details = "---- this computer ----\nProcessor  Example CPU, 8 cores, 16 threads\nDrive      C: 1 TB, noted from C:\\Users\\Riley\\stuff\n";
        string log = string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i:00000} of the log, padded to some length here\n"));
        string all = Feedback.WithDetails(details, log, "Riley", "RILEY-PC", @"C:\Users\Riley");
        True(all.StartsWith("---- this computer ----"), "the details come first");
        True(all.Contains("Example CPU, 8 cores, 16 threads"), "whole");
        True(!all.Contains("Riley"), "and through the same redaction as the log");
        True(all.Length <= Feedback.LogMaxChars, "within the limit");
        True(all.Contains("line 04999"), "the log's newest lines kept");
        True(!all.Contains("line 00000"), "its oldest dropped");
        Eq("short log", Feedback.WithDetails("", "short log", "Riley", "RILEY-PC", @"C:\Users\Riley"), "no details: just the log");
    }
}
