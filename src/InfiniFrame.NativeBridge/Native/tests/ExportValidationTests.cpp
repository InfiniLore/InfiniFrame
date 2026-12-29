#include <gtest/gtest.h>
#include <cerrno>
#include <memory>
#include <stdexcept>
#include <thread>

#include "Runtime/Internal/Interop/Exports/ExportValidation.h"

namespace {
    using namespace infiniframe::exports;

    int LastErrorCode() {
#ifdef _WIN32
        return static_cast<int>(GetLastError());
#else
        return errno;
#endif
    }

    class ExportValidation : public ::testing::Test {
        void SetUp() override {
            SetSuccess();
        }

        void TearDown() override {
            SetSuccess();
        }
    };
}

TEST_F(ExportValidation, SuccessClearsStatusMessageAndPlatformError) {
    SetFailure(InteropStatus::OperationFailed, "failed");
    EXPECT_EQ(LastErrorCode(), static_cast<int>(InteropStatus::OperationFailed));
    const std::unique_ptr<const char[]> message(GetLastErrorMessageCopy());

    SetSuccess();
    EXPECT_EQ(LastErrorCode(), 0);
    EXPECT_EQ(g_lastStatus, InteropStatus::Succeeded);
    EXPECT_EQ(GetLastErrorMessageCopy(), nullptr);
    EXPECT_STREQ(message.get(), "failed");
}

TEST_F(ExportValidation, DistinguishesNullInputsFromNullOutputs) {
    int value = 42;
    EXPECT_TRUE(EnsureNotNull(&value, "value"));
    EXPECT_TRUE(EnsureOutNotNull(&value, "result"));
    EXPECT_EQ(g_lastStatus, InteropStatus::Succeeded);

    EXPECT_FALSE(EnsureNotNull<int>(nullptr, "value"));
    EXPECT_EQ(g_lastStatus, InteropStatus::InvalidArgument);
    EXPECT_EQ(g_lastErrorMessage, "Argument 'value' is null.");

    EXPECT_FALSE(EnsureOutNotNull<int>(nullptr, "result"));
    EXPECT_EQ(g_lastStatus, InteropStatus::OutParameterSetToInvalidNull);
    EXPECT_EQ(g_lastErrorMessage, "Argument 'result' is null.");
}

TEST_F(ExportValidation, ResetsOnlyPresentOutputs) {
    int first = 12;
    int second = 34;
    ResetOut2(&first, &second);
    EXPECT_EQ(first, 0);
    EXPECT_EQ(second, 0);

    ResetOut2<int>(nullptr, &second, -1);
    EXPECT_EQ(second, -1);
    ResetOut2<int>(&first, nullptr, 7);
    EXPECT_EQ(first, 7);
}

TEST_F(ExportValidation, TranslatesExceptionTypeAndMessage) {
    EXPECT_EQ(TranslateException(std::invalid_argument("invalid")), InteropStatus::InvalidArgument);
    EXPECT_EQ(g_lastStatus, InteropStatus::InvalidArgument);
    EXPECT_EQ(g_lastErrorMessage, "invalid");

    EXPECT_EQ(TranslateException(std::runtime_error("failed")), InteropStatus::OperationFailed);
    EXPECT_EQ(g_lastStatus, InteropStatus::OperationFailed);
    EXPECT_EQ(g_lastErrorMessage, "failed");
}

TEST_F(ExportValidation, ErrorStateIsLocalToTheCallingThread) {
    SetFailure(InteropStatus::InvalidArgument, "caller");
    std::thread worker([] {
        EXPECT_EQ(g_lastStatus, InteropStatus::Succeeded);
        EXPECT_TRUE(g_lastErrorMessage.empty());
        SetFailure(InteropStatus::OperationFailed, "worker");
    });
    worker.join();
    EXPECT_EQ(g_lastStatus, InteropStatus::InvalidArgument);
    EXPECT_EQ(g_lastErrorMessage, "caller");
}
