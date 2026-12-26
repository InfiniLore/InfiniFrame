#include <gtest/gtest.h>
#include <cstdint>
#include <string>

#include "Runtime/Internal/WebView/CustomSchemeResponse.h"

namespace {
    using namespace infiniframe;

    class SchemeResponse : public ::testing::Test {
        protected:
        int releases = 0;
        CustomSchemeResponse response{};

        void SetUp() override {
            response.StructSize = sizeof(response);
            response.AbiVersion = CustomSchemeResponse::CurrentAbiVersion;
            response.StatusCode = 200;
            response.BodyKind = static_cast<uint32_t>(CustomSchemeBodyKind::Buffered);
            response.ContentTypeUtf8 = "text/plain";
            response.ReasonPhraseUtf8 = "OK";
            response.HeadersUtf8 = "";
            response.OwnerContext = &releases;
            response.Release = [](void* owner) { ++*static_cast<int*>(owner); };
        }
    };
}

TEST_F(SchemeResponse, RejectsTruncatedAndIncompatibleDescriptors) {
    ASSERT_TRUE(IsValidCustomSchemeResponse(response));
    auto invalid = response;
    --invalid.StructSize;
    EXPECT_FALSE(IsValidCustomSchemeResponse(invalid));
    invalid = response;
    ++invalid.AbiVersion;
    EXPECT_FALSE(IsValidCustomSchemeResponse(invalid));
    invalid = response;
    invalid.BodyKind = 0;
    EXPECT_FALSE(IsValidCustomSchemeResponse(invalid));
}

TEST_F(SchemeResponse, AcceptsOnlyHttpStatusRange) {
    response.StatusCode = 99;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
    response.StatusCode = 100;
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    response.StatusCode = 599;
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    response.StatusCode = 600;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
}

TEST_F(SchemeResponse, BufferedBodyRequiresStorageOnlyWhenNonempty) {
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    response.ContentLength = 1;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));

    const uint8_t byte = 42;
    response.Body = &byte;
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    response.ContentLength = CustomSchemeResponse::MaxBufferedBodyBytes + 1;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
}

TEST_F(SchemeResponse, StreamNeedsReaderAndCannotAlsoSupplyBufferedBytes) {
    response.BodyKind = static_cast<uint32_t>(CustomSchemeBodyKind::Stream);
    response.ContentLength = CustomSchemeResponse::UnknownContentLength;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));

    response.ReadBody = [](void*, uint8_t*, uint64_t, uint64_t* read) {
        *read = 0;
        return 0;
    };
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    const uint8_t byte = 42;
    response.Body = &byte;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
}

TEST_F(SchemeResponse, RejectsMissingOwnershipInformation) {
    response.OwnerContext = nullptr;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
    response.OwnerContext = &releases;
    response.Release = nullptr;
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
}

TEST_F(SchemeResponse, LimitsContentTypeAndRejectsControlCharacters) {
    std::string type(MaxCustomSchemeContentTypeBytes, 'a');
    response.ContentTypeUtf8 = type.c_str();
    EXPECT_TRUE(IsValidCustomSchemeResponse(response));
    type += 'b';
    response.ContentTypeUtf8 = type.c_str();
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));

    response.ContentTypeUtf8 = "text/plain";
    response.ReasonPhraseUtf8 = "OK\r\nX-Test: value";
    EXPECT_FALSE(IsValidCustomSchemeResponse(response));
}

TEST_F(SchemeResponse, LeaseReleasesRejectedResponseExactlyOnce) {
    response.StatusCode = 0;
    {
        CustomSchemeResponseLease lease(response);
        EXPECT_FALSE(IsValidCustomSchemeResponse(response));
        EXPECT_EQ(releases, 0);
    }
    EXPECT_EQ(releases, 1);
    EXPECT_EQ(response.OwnerContext, nullptr);
}

TEST_F(SchemeResponse, TransferredLeaseLeavesCleanupToConsumer) {
    {
        CustomSchemeResponseLease lease(response);
        lease.TransferOwnership();
    }
    EXPECT_EQ(releases, 0);
    ASSERT_EQ(response.OwnerContext, &releases);
    response.Release(response.OwnerContext);
    EXPECT_EQ(releases, 1);
}

TEST(SchemeHeaders, ParsesRepeatedHeadersInOrderAndRejectsMalformedBlocks) {
    const auto headers = ParseCustomSchemeResponseHeaders("X-Test: one\r\nX-Test:two");
    ASSERT_EQ(headers.size(), 2u);
    EXPECT_EQ(headers[0].first, "X-Test");
    EXPECT_EQ(headers[0].second, "one");
    EXPECT_EQ(headers[1].first, "X-Test");
    EXPECT_EQ(headers[1].second, "two");
    EXPECT_TRUE(ParseCustomSchemeResponseHeaders("X-Test: one\r\nBad Name: two").empty());
    EXPECT_TRUE(ParseCustomSchemeResponseHeaders("X-Test: one\nInjected: two").empty());
}
