//-----------------------------------------------------------------------------
// <copyright file="RequestPreferenceHelpersTest.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Microsoft.AspNet.OData.Interfaces;
using Xunit;

namespace Microsoft.AspNet.OData.Test
{
    public class RequestPreferenceHelpersTest
    {
        [Theory]
        [InlineData("", false, -1)]
        [InlineData("maxpagesize=", false, -1)]
        [InlineData("maxpagesize=0", false, 0)]
        [InlineData("maxpagesize=2147483647", true, int.MaxValue)]
        [InlineData("maxpagesize=2147483648", false, -1)]
        [InlineData("maxpagesize=12text", true, 12)]
        [InlineData("maxpagesize=+2", false, -1)]
        [InlineData("maxpagesize= 2", false, -1)]
        [InlineData("maxpagesize=\u0661", false, -1)]
        [InlineData("ODATA.MAXPAGESIZE=3", true, 3)]
        public void PageSizePreferencePreservesNumericPrefix(string preference, bool expected, int expectedSize)
        {
            var headers = new FakeWebApiHeaders(preference);
            Assert.Equal(expected, RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
            Assert.Equal(expectedSize, size);
        }

        [Fact]
        public void PageSizePreferencePreservesCurrentCultureSigns()
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                culture.NumberFormat.PositiveSign = "1";
                culture.NumberFormat.NegativeSign = "\u0661";
                Thread.CurrentThread.CurrentCulture = culture;
                var headers = new FakeWebApiHeaders("maxpagesize=123");
                Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
                Assert.Equal(23, size);
                headers = new FakeWebApiHeaders("maxpagesize=\u06612");
                Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out size));
                Assert.Equal(-1, size);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

#if NETCORE
        [Fact]
        public void PageSizePreferenceUsesLinearDigitAllocation()
        {
            const int digits = 4096;
            var headers = new FakeWebApiHeaders("maxpagesize=" + new string('0', digits) + "7");
            Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out _));
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(result);
            Assert.Equal(7, size);
            Assert.True(allocated < 8L * digits + 4096, $"Allocated {allocated} bytes.");
        }
#endif

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsFalse_WhenMaxPageSizeIsZero()
        {
            // Arrange
            var headers = new FakeWebApiHeaders("maxpagesize=0");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert - a client-supplied maxpagesize=0 must not disable server-driven paging
            Assert.False(result);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsFalse_WhenMaxPageSizeIsNegative()
        {
            // Arrange
            var headers = new FakeWebApiHeaders("maxpagesize=-5");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsTrue_WithPageSize_WhenMaxPageSizeIsPositive()
        {
            // Arrange
            var headers = new FakeWebApiHeaders("maxpagesize=10");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.True(result);
            Assert.Equal(10, pageSize);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_IsCaseInsensitive()
        {
            // Arrange
            var headers = new FakeWebApiHeaders("MaxPageSize=15");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.True(result);
            Assert.Equal(15, pageSize);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsTrue_WithPageSize_ForODataMaxPageSize()
        {
            // Arrange
            var headers = new FakeWebApiHeaders("odata.maxpagesize=20");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert - back-compat: odata.maxpagesize is still honored when positive
            Assert.True(result);
            Assert.Equal(20, pageSize);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsFalse_ForBareMaxPageSizeToken_WithoutThrowing()
        {
            // Arrange - a bare "maxpagesize" token with no "=value" must not throw IndexOutOfRange
            var headers = new FakeWebApiHeaders("maxpagesize");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_ReturnsFalse_WhenNoPreferHeaderPresent()
        {
            // Arrange
            var headers = new FakeWebApiHeaders();

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_MaxPageSizeZeroSupersedesODataMaxPageSize_ReturnsFalse()
        {
            // Arrange - maxpagesize supersedes odata.maxpagesize; the 0 must win and disable paging
            var headers = new FakeWebApiHeaders("maxpagesize=0, odata.maxpagesize=20");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void RequestPrefersMaxPageSize_MaxPageSizeSupersedesODataMaxPageSize_ReturnsMaxPageSizeValue()
        {
            // Arrange - when both are present and positive, maxpagesize wins
            var headers = new FakeWebApiHeaders("maxpagesize=5, odata.maxpagesize=20");

            // Act
            var result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize);

            // Assert
            Assert.True(result);
            Assert.Equal(5, pageSize);
        }

        private sealed class FakeWebApiHeaders : IWebApiHeaders
        {
            private readonly IDictionary<string, IEnumerable<string>> _headers =
                new Dictionary<string, IEnumerable<string>>(StringComparer.OrdinalIgnoreCase);

            public FakeWebApiHeaders(string preferHeaderValue = null)
            {
                if (preferHeaderValue != null)
                {
                    _headers[RequestPreferenceHelpers.PreferHeaderName] = new[] { preferHeaderValue };
                }
            }

            public bool TryGetValues(string key, out IEnumerable<string> values)
            {
                return _headers.TryGetValue(key, out values);
            }
        }
    }
}
