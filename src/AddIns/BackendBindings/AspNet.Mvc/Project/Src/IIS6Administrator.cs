// Copyright (c) 2014 AlphaSierraPapa for the SharpDevelop Team
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy of this
// software and associated documentation files (the "Software"), to deal in the Software
// without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons
// to whom the Software is furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
// PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE
// FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.

using System;

namespace ICSharpCode.AspNet.Mvc
{
	public class IIS6Administrator : IISAdministrator
	{
		const string IIS_WEB_LOCATION = "IIS://localhost/W3SVC/1/Root";

		public IIS6Administrator(WebProjectProperties properties)
			: base(properties)
		{
		}
		
		public override bool IsIISInstalled()
		{
			return WebProjectService.IsIISInstalled;
		}
		
		public override void CreateVirtualDirectory(WebProject project)
		{
			// .NET 10 port: this used System.EnterpriseServices.Internal.IISVirtualRoot, a
			// COM+ helper for the IIS6 metabase. System.EnterpriseServices (COM+) does not
			// exist on modern .NET and the IIS6 metabase API it wrapped is long gone - IIS7
			// replaced it in 2008 with Microsoft.Web.Administration, which is what the
			// sibling IIS7 administrator uses.
			//
			// Throwing rather than silently doing nothing: the caller treats a failure here
			// as fatal for the operation (it already threw ApplicationException on error),
			// and quietly not creating the virtual directory would leave the user with a
			// web project that cannot be served, with no indication why.
			throw new NotSupportedException(
				"Creating an IIS6 virtual directory is not supported on .NET 10: it required the COM+ "
				+ "IIS metabase API (System.EnterpriseServices). Use IIS7 or later.");
		}
	}
}
