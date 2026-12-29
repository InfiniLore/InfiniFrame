#include <gtest/gtest.h>
#include <memory>
#include <string>
#include <vector>

#include "Runtime/Internal/Interop/Exports/ExportStringHelpers.h"
#include "Runtime/Internal/Interop/Types/Basic.h"
#include "Runtime/Internal/Utilities/StringArrayCopy.h"
#include "Runtime/Internal/Utilities/StringCopy.h"

using namespace infiniframe::exports;

TEST(StringCopy, OwnsAllBytesIncludingEmbeddedNullsAndTerminator) {
    std::string input("a\0b", 3);
    const std::unique_ptr<char[]> copy(AllocateStringCopy(input));
    ASSERT_NE(copy, nullptr);
    input[0] = 'x';
    EXPECT_EQ(std::string(copy.get(), 4), std::string("a\0b\0", 4));
}

TEST(StringCopy, DistinguishesNullAndEmptyInputs) {
    EXPECT_EQ(DuplicateString(nullptr), nullptr);
    EXPECT_STREQ(NullToEmpty(nullptr), "");
    EXPECT_STREQ(NullToEmpty("text"), "text");

    const std::unique_ptr<const char[]> empty(DuplicateString(""));
    const std::unique_ptr<char[]> allocated(AllocateStringCopy(""));
    EXPECT_STREQ(empty.get(), "");
    EXPECT_STREQ(allocated.get(), "");
}

TEST(StringCopy, DuplicateSurvivesMutationOfSource) {
    char input[] = "original";
    const std::unique_ptr<const char[]> copy(DuplicateString(input));
    input[0] = 'X';
    EXPECT_STREQ(copy.get(), "original");
}

TEST(StringArray, EmptyInputNeedsNoAllocation) {
    EXPECT_EQ(AllocateStringArray(0), nullptr);
    EXPECT_EQ(AllocateStringArrayCopy({}), nullptr);
    FreeStringArray(nullptr, 0);
}

TEST(StringArray, PartiallyFilledArrayCanBeReleased) {
    auto** values = AllocateStringArray(3);
    ASSERT_NE(values, nullptr);
    EXPECT_EQ(values[0], nullptr);
    EXPECT_EQ(values[1], nullptr);
    EXPECT_EQ(values[2], nullptr);
    values[1] = AllocateStringCopy("middle");
    FreeStringArray(values, 3);
}

TEST(StringArray, CopiesNativeStringsToIndependentUtf8Buffers) {
#ifdef _WIN32
    std::vector<NativeString> input{L"first", L"", L"\u03A9"};
#else
    std::vector<NativeString> input{"first", "", "\xCE\xA9"};
#endif
    auto** values = AllocateStringArrayCopy(input);
    ASSERT_NE(values, nullptr);
    input[0][0] = 'X';
    EXPECT_STREQ(values[0], "first");
    EXPECT_STREQ(values[1], "");
    EXPECT_STREQ(values[2], "\xCE\xA9");
    FreeStringArray(values, static_cast<int>(input.size()));
}
