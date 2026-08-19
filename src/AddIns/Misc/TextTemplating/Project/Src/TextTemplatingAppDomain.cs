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
using System.IO;
using System.Reflection;

namespace ICSharpCode.TextTemplating
{
	/// <summary>
	/// Used to host T4 template execution in its own AppDomain; now runs templates in the
	/// current one.
	/// </summary>
	/// <remarks>
	/// .NET 10 port: secondary AppDomains do not exist on modern .NET, so this no longer
	/// creates one. <see cref="AppDomain"/> returns null, which is the T4 host contract's
	/// signal for "run the template in the current AppDomain" - see
	/// TextTemplatingHost.ProvideTemplatingAppDomain, an override of Mono.TextTemplating's
	/// host base, which passes this value straight through to the engine.
	///
	/// The trade-off is real and worth knowing: the compiled template assembly can no
	/// longer be unloaded, so each transform leaks one assembly into the SharpDevelop
	/// process for the rest of the session. Restoring isolation means a collectible
	/// AssemblyLoadContext, which is a rewrite of the T4 host rather than a retarget.
	///
	/// The interface and factory are kept intact: they are the seam the unit tests fake.
	/// </remarks>
	public class TextTemplatingAppDomain : ITextTemplatingAppDomain
	{
		public TextTemplatingAppDomain(string applicationBase)
		{
		}
		
		public AppDomain AppDomain {
			get { return null; }
		}
		
		public void Dispose()
		{
		}
	}
}
