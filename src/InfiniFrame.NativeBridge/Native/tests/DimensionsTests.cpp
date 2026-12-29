#include <gtest/gtest.h>
#include <limits>

#include "Runtime/Internal/Utilities/Dimensions.h"

TEST(Dimensions, ClampsExtremeValuesToWindowLimits) {
    EXPECT_EQ(clampDimension(std::numeric_limits<int>::lowest()), MinWindowDimension);
    EXPECT_EQ(clampDimension(std::numeric_limits<int>::max()), MaxWindowDimension);
}

TEST(Dimensions, PreservesInclusiveLimitsAndDefaultSize) {
    EXPECT_EQ(clampDimension(MinWindowDimension), MinWindowDimension);
    EXPECT_EQ(clampDimension(DefaultWindowWidth), DefaultWindowWidth);
    EXPECT_EQ(clampDimension(DefaultWindowHeight), DefaultWindowHeight);
    EXPECT_EQ(clampDimension(MaxWindowDimension), MaxWindowDimension);
}

TEST(Dimensions, HonorsCustomAndFixedBounds) {
    EXPECT_EQ(clampDimension(10, 20, 40), 20);
    EXPECT_EQ(clampDimension(30, 20, 40), 30);
    EXPECT_EQ(clampDimension(50, 20, 40), 40);
    EXPECT_EQ(clampDimension(0, 25, 25), 25);
}
