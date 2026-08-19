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
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows.Forms;
using System.Xml;
using System.Linq;

using ICSharpCode.Core;
using ICSharpCode.SharpDevelop.Gui;
using ICSharpCode.SharpDevelop.Parser;

namespace ICSharpCode.SharpDevelop.Project.Commands
{
	public class AddReferenceToProject : AbstractMenuCommand
	{
		public override void Run()
		{
			AbstractProjectBrowserTreeNode node = Owner as AbstractProjectBrowserTreeNode;
			IProject project = (node != null) ? node.Project : ProjectService.CurrentProject;
			if (project == null) {
				return;
			}
			LoggingService.Info("Show add reference dialog for " + project.FileName);
			using (SelectReferenceDialog selDialog = new SelectReferenceDialog(project)) {
				if (selDialog.ShowDialog(SD.WinForms.MainWin32Window) == DialogResult.OK) {
					var duplicateReferences = new List<string>();
					foreach (ReferenceProjectItem reference in selDialog.ReferenceInformations) {
						var thisReference = reference;
						if (project.Items.OfType<ReferenceProjectItem>().All(r => r.ShortName != thisReference.ShortName)) {
							ProjectService.AddProjectItem(project, reference);
						}
					}
					project.Save();
				}
			}
		}
	}
	
	// --- .NET 10 port -------------------------------------------------------
	// "Add Web Reference" / "Add Service Reference" were built on ASMX discovery
	// (System.Web.Services.Discovery.DiscoveryClientProtocol) and WCF metadata
	// (System.ServiceModel), neither of which exists on modern .NET.
	//
	// The command classes are kept — the AddIn manifest binds these menu items by
	// type name, so deleting them would break AddIn tree loading at startup — but
	// they now report that the feature is unavailable instead of failing obscurely.
	// Restoring the feature means reimplementing discovery on top of a supported
	// WSDL/metadata stack; see the port notes.

	static class WebServiceReferenceSupport
	{
		internal const string NotSupportedMessage =
			"Web and service references are not available in this build: the ASMX discovery " +
			"and WCF metadata APIs they relied on do not exist on .NET 10.";

		internal static void ReportUnsupported()
		{
			MessageService.ShowWarning(NotSupportedMessage);
		}
	}

	public class RefreshWebReference : AbstractMenuCommand
	{
		public override void Run()
		{
			WebServiceReferenceSupport.ReportUnsupported();
		}
	}

	public class AddWebReferenceToProject : AbstractMenuCommand
	{
		public override void Run()
		{
			WebServiceReferenceSupport.ReportUnsupported();
		}
	}

	public class AddServiceReferenceToProject : AbstractMenuCommand
	{
		public override void Run()
		{
			WebServiceReferenceSupport.ReportUnsupported();
		}
	}
	
	public class RefreshReference : AbstractMenuCommand
	{
		public override void Run()
		{
			var node = Owner as ReferenceNode;
			if (node != null) {
				ReferenceProjectItem item = node.ReferenceProjectItem;
				if (item != null) {
					SD.AssemblyParserService.RefreshAssembly(item.FileName);
				}
			}
		}
	}
}
