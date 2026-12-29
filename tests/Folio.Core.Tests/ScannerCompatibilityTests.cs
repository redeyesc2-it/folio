using System.Reflection;
using System.Runtime.InteropServices;
using Folio.Core.Scanning;
using Xunit;

namespace Folio.Core.Tests;

public class ScannerCompatibilityTests
{
    [Theory]
    [InlineData(150, new[] { 150, 200, 100, 75, 240, 300, 400, 600, 1200 })]
    [InlineData(300, new[] { 300, 240, 400, 200, 150, 100, 75, 600, 1200 })]
    [InlineData(600, new[] { 600, 400, 300, 240, 200, 150, 100, 75, 1200 })]
    [InlineData(1200, new[] { 1200, 600, 400, 300, 240, 200, 150, 100, 75 })]
    public void Resolution_candidates_start_with_the_request_then_try_nearest_common_values(int requested, int[] expected)
    {
        Assert.Equal(expected, WiaScannerService.BuildResolutionCandidates(requested));
    }

    [Fact]
    public void Resolution_candidates_always_contain_every_common_value_once_and_respect_the_requested_value()
    {
        int[] candidates = WiaScannerService.BuildResolutionCandidates(200);
        Assert.Equal(200, candidates[0]);
        Assert.Equal(candidates.Length, candidates.Distinct().Count());
        foreach (int dpi in new[] { 75, 100, 150, 200, 240, 300, 400, 600, 1200 })
        {
            Assert.Contains(dpi, candidates);
        }
    }

    [Fact]
    public void Resolution_candidates_clamp_nonsense_requests_before_choosing_a_fallback()
    {
        Assert.Equal(50, WiaScannerService.BuildResolutionCandidates(0)[0]);
        Assert.Equal(2400, WiaScannerService.BuildResolutionCandidates(99999)[0]);
    }

    [Theory]
    [InlineData(0x80210001, ScannerErrorKind.General)]
    [InlineData(0x80210002, ScannerErrorKind.PaperJam)]
    [InlineData(0x80210003, ScannerErrorKind.PaperEmpty)]
    [InlineData(0x80210004, ScannerErrorKind.PaperProblem)]
    [InlineData(0x80210005, ScannerErrorKind.Offline)]
    [InlineData(0x80210006, ScannerErrorKind.Busy)]
    [InlineData(0x80210007, ScannerErrorKind.WarmingUp)]
    [InlineData(0x80210008, ScannerErrorKind.UserIntervention)]
    [InlineData(0x80210009, ScannerErrorKind.DeviceNotFound)]
    [InlineData(0x8021000A, ScannerErrorKind.Communication)]
    [InlineData(0x8021000B, ScannerErrorKind.InvalidSettings)]
    [InlineData(0x8021000C, ScannerErrorKind.InvalidSettings)]
    [InlineData(0x8021000D, ScannerErrorKind.DeviceLocked)]
    [InlineData(0x8021000E, ScannerErrorKind.DriverError)]
    [InlineData(0x8021000F, ScannerErrorKind.DriverError)]
    [InlineData(0x80210010, ScannerErrorKind.CoverOpen)]
    [InlineData(0x80210011, ScannerErrorKind.LampOff)]
    [InlineData(0x80210012, ScannerErrorKind.NoImage)]
    [InlineData(0x80210013, ScannerErrorKind.Communication)]
    [InlineData(0x80210014, ScannerErrorKind.MultiFeed)]
    [InlineData(0x80040154, ScannerErrorKind.WiaUnavailable)]
    [InlineData(0x80070005, ScannerErrorKind.DeviceLocked)]
    [InlineData(0x800700AA, ScannerErrorKind.Busy)]
    [InlineData(0x80070015, ScannerErrorKind.Offline)]
    [InlineData(0x8007048F, ScannerErrorKind.Offline)]
    [InlineData(0x8007001F, ScannerErrorKind.Communication)]
    [InlineData(0x80070002, ScannerErrorKind.DeviceNotFound)]
    [InlineData(0x80070490, ScannerErrorKind.DeviceNotFound)]
    public void HResult_is_mapped_to_a_scanner_error_kind(uint hresult, ScannerErrorKind expected)
    {
        Assert.Equal(expected, WiaScannerService.ClassifyHResult(unchecked((int)hresult)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x80004005)]
    [InlineData(0x80210099)]
    public void Unknown_HResults_stay_unknown(uint hresult)
    {
        Assert.Equal(ScannerErrorKind.Unknown, WiaScannerService.ClassifyHResult(unchecked((int)hresult)));
    }

    [Fact]
    public void Exception_classification_unwraps_reflection_and_aggregate_wrappers()
    {
        var com = new COMException("paper jam", unchecked((int)0x80210002));

        Assert.Equal(ScannerErrorKind.PaperJam, WiaScannerService.ClassifyException(com));
        Assert.Equal(ScannerErrorKind.PaperJam, WiaScannerService.ClassifyException(new TargetInvocationException(com)));
        Assert.Equal(ScannerErrorKind.PaperJam, WiaScannerService.ClassifyException(new AggregateException(com)));
        Assert.Equal(ScannerErrorKind.PaperJam, WiaScannerService.ClassifyException(new Exception("wrapper", new TargetInvocationException(com))));
    }

    [Fact]
    public void Exception_classification_honours_scanner_exceptions_and_ignores_plain_exceptions()
    {
        Assert.Equal(ScannerErrorKind.FeederUnavailable, WiaScannerService.ClassifyException(new ScannerException(ScannerErrorKind.FeederUnavailable, "feeder")));
        Assert.Equal(
            ScannerErrorKind.WarmingUp,
            WiaScannerService.ClassifyException(new Exception("outer", new ScannerException(ScannerErrorKind.WarmingUp, "warming up"))));
        Assert.Equal(ScannerErrorKind.Unknown, WiaScannerService.ClassifyException(new InvalidOperationException("plain")));
        Assert.Equal(ScannerErrorKind.Unknown, WiaScannerService.ClassifyException(null));
    }

    [Fact]
    public void Scanner_exception_defaults_to_unknown_kind_and_keeps_its_message()
    {
        var legacy = new ScannerException("plain message");
        Assert.Equal(ScannerErrorKind.Unknown, legacy.Kind);
        Assert.Equal("plain message", legacy.Message);

        var inner = new InvalidOperationException("inner");
        var wrapped = new ScannerException("wrapped", inner);
        Assert.Equal(ScannerErrorKind.Unknown, wrapped.Kind);
        Assert.Same(inner, wrapped.InnerException);
    }
}
