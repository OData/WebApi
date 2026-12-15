//-----------------------------------------------------------------------------
// <copyright file="RequestPreferenceHelpers.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNet.OData.Interfaces;

namespace Microsoft.AspNet.OData
{
    internal static class RequestPreferenceHelpers
    {
        public const string PreferHeaderName = "Prefer";
        public const string ReturnContentHeaderValue = "return=representation";
        public const string ReturnNoContentHeaderValue = "return=minimal";
        public const string ODataMaxPageSize = "odata.maxpagesize";
        public const string MaxPageSize = "maxpagesize";

        internal static bool RequestPrefersReturnContent(IWebApiHeaders headers)
        {
            IEnumerable<string> preferences = null;
            if (headers.TryGetValues(PreferHeaderName, out preferences))
            {
                return (preferences.FirstOrDefault(s => s.IndexOf(ReturnContentHeaderValue, StringComparison.OrdinalIgnoreCase) >= 0) != null);
            }
            return false;
        }

        internal static bool RequestPrefersReturnNoContent(IWebApiHeaders headers)
        {
            IEnumerable<string> preferences = null;
            if (headers.TryGetValues(PreferHeaderName, out preferences))
            {
                return (preferences.FirstOrDefault(s => s.IndexOf(ReturnNoContentHeaderValue, StringComparison.OrdinalIgnoreCase) >= 0) != null);
            }
            return false;
        }

        internal static bool RequestPrefersMaxPageSize(IWebApiHeaders headers, out int pageSize)
        {
            pageSize = -1;
            IEnumerable<string> preferences = null;
            if (headers.TryGetValues(PreferHeaderName, out preferences))
            {
                pageSize = GetMaxPageSize(preferences, MaxPageSize);
                if (pageSize < 0)
                {
                    // maxpagesize supersedes odata.maxpagesize, so only fall back to odata.maxpagesize
                    // when no maxpagesize preference was supplied.
                    pageSize = GetMaxPageSize(preferences, ODataMaxPageSize);
                }

                // Preferred max page size is only honored when it is a positive integer.
                // A value of 0 (or any non-positive value) is not a meaningful page size; ignore it
                return pageSize > 0;
            }

            return false;
        }

        private static int GetMaxPageSize(IEnumerable<string> preferences, string preferenceHeaderName)
        {
            const int Failed = -1;
            string maxPageSize = preferences.FirstOrDefault(s => s.IndexOf(preferenceHeaderName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (String.IsNullOrEmpty(maxPageSize))
            {
                return Failed;
            }
            else
            {
                int index = maxPageSize.IndexOf(preferenceHeaderName, StringComparison.OrdinalIgnoreCase) + preferenceHeaderName.Length;
                int start = index;
                int length = 0;
                // A bare token (e.g. "Prefer: maxpagesize" with no "=value"), should not throw
                if (index < maxPageSize.Length && maxPageSize[index++] == '=')
                {
                    start = index;
                    while (index < maxPageSize.Length && Char.IsDigit(maxPageSize[index]))
                    {
                        index++;
                    }

                    length = index - start;
                }
                int pageSize = -1;
                // Preserve the existing digit boundary and culture-sensitive parsing, including custom signs.
                if (length != 0 && Int32.TryParse(maxPageSize.Substring(start, length), out pageSize))
                {
                    return pageSize;
                }
            }
            return Failed;
        }
        internal static string GetRequestPreferHeader(IWebApiHeaders headers)
        {
            IEnumerable<string> values;
            if (headers.TryGetValues(PreferHeaderName, out values))
            {
                // If there are many "Prefer" headers, pick up the first one.
                return values.FirstOrDefault();
            }

            return null;
        }
    }
}
