// The link between the app and its elevated helper: command line and report.
// Nothing is elevated here; the test plays both sides.
#include "somike/core/elevated_tool.h"

#include <windows.h>
#include <shellapi.h>

#include <gtest/gtest.h>

#include "somike/core/report_pipe.h"
#include "somike/core/user_account.h"

namespace somike::core {
namespace {

TEST(ElevatedTool, ArgumentsSurviveTheCommandLine) {
    const std::vector<std::wstring> arguments = {
        L"install", L"--endpoint", L"{0.0.1.00000000}.{a1b2c3d4-1111-2222-3333-444455556666}",
        L"", L"with space", L"quote\"inside", L"x\" --strategy replace \"", L"C:\\path\\", L"\\\\\"", L"tab\there"};
    const std::wstring line = L"tool.exe " + BuildCommandLine(arguments);
    int count = 0;
    LPWSTR* parsed = ::CommandLineToArgvW(line.c_str(), &count);
    ASSERT_NE(parsed, nullptr);
    EXPECT_EQ(std::vector<std::wstring>(parsed + 1, parsed + count), arguments);
    ::LocalFree(parsed);
}

TEST(ElevatedTool, PipeNamesAreNeverPaths) {
    EXPECT_TRUE(IsReportPipeName(L"somike-report-0123456789abcdef0123456789abcdef"));
    for (const wchar_t* bad : {L"", L"somike-report-", L"somike-report-0123456789abcdef0123456789abcde/",
                               L"..\\..\\C:\\Windows\\System32\\drivers\\etc\\hosts",
                               L"somike-report-0123456789ABCDEF0123456789abcdef",
                               L"somike-report-0123456789abcdef0123456789abcdef0"}) {
        EXPECT_FALSE(IsReportPipeName(bad)) << bad;
        EXPECT_EQ(SendReport(bad, "x"), E_INVALIDARG);
    }
}

TEST(ElevatedTool, ReportArrivesEvenIfTheHelperIsFasterThanTheApp) {
    ReportPipe pipe;
    ASSERT_EQ(pipe.Create(), S_OK);
    std::string report(kMaxReportBytes, 'x');
    report += "last line";
    ASSERT_EQ(SendReport(pipe.name(), report), S_OK);  // finished before anybody reads
    const std::string received = pipe.Collect(::GetCurrentProcess());
    EXPECT_EQ(received.size(), kMaxReportBytes);
    EXPECT_TRUE(received.ends_with("last line"));
}

TEST(ElevatedTool, OnlyTheStartedProcessMayReport) {
    // cmd.exe stands in for the helper; the report comes from this process instead.
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION process{};
    wchar_t command[] = L"cmd.exe /c exit 0";
    ASSERT_TRUE(::CreateProcessW(nullptr, command, nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr,
                                 &startup, &process));
    {
        ReportPipe pipe;
        ASSERT_EQ(pipe.Create(), S_OK);
        ASSERT_EQ(SendReport(pipe.name(), "forged"), S_OK);
        EXPECT_EQ(pipe.Collect(process.hProcess), "");
    }
    {
        ReportPipe silent;
        ASSERT_EQ(silent.Create(), S_OK);
        EXPECT_EQ(silent.Collect(process.hProcess), "") << "a helper that never reports must not block";
    }
    ::CloseHandle(process.hThread);
    ::CloseHandle(process.hProcess);
}

TEST(ElevatedTool, KnowsWhoUsesThisSession) {
    const std::wstring sid = CurrentUserSid();
    EXPECT_FALSE(sid.empty());
}

}  // namespace
}  // namespace somike::core
