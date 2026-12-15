namespace RADPlaywright.Tools
{
	using System;
	using System.Linq;
	using System.Threading.Tasks;
	using Microsoft.Playwright;
	using Skyline.DataMiner.CICD.Tools.WinEncryptedKeys.Lib;

	public class Authentication
	{
		private const int MaxTries = 3;

		public static string StorageStatePath => "./.playwright/.auth/state.json";

		public static async Task LoginAsync(IPage page, Credentials credentials)
		{
			if (page is null)
			{
				throw new ArgumentNullException(nameof(page));
			}

			if (credentials is null)
			{
				throw new ArgumentNullException(nameof(credentials));
			}

			await page.Context.Tracing.GroupAsync("Log in");

			try
			{
				for (int attempt = 1; attempt <= MaxTries; attempt++)
				{
					try
					{
						var loginFrame = await GetLoginFrameAsync(page);
						if (loginFrame != null)
						{
							await DaasLoginAsync(loginFrame, credentials);
							await LocalLoginAsync(loginFrame, credentials);
						}

						await Task.WhenAny(
							page.Locator("dma-home").WaitForAsync(new() { State = WaitForSelectorState.Visible }),
							page.Locator("dma-app-ui").WaitForAsync(new() { State = WaitForSelectorState.Visible }));

						Directory.CreateDirectory(Path.GetDirectoryName(StorageStatePath));
						await page.Context.StorageStateAsync(new() { Path = StorageStatePath });

						return; // Exit if successful
					}
					catch (Exception)
					{
						if (attempt >= MaxTries)
							throw;
						await page.WaitForTimeoutAsync(1000); // Retry delay
					}
				}
			}
			finally
			{
				await page.Context.Tracing.GroupEndAsync();
			}
		}

		/// <summary>
		/// Looks up the frame that actually hosts the login UI. The login page can either be rendered
		/// directly in the main page, or embedded in a child iframe (e.g. "/auth/login?...&amp;strategy=iframe").
		/// Returns the main frame if no dedicated login iframe is found (e.g. a session is already active).
		/// </summary>
		private static async Task<IFrame> GetLoginFrameAsync(IPage page, int timeoutMs = 10000)
		{
			var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
			do
			{
				var loginFrame = page.Frames.FirstOrDefault(f => f.Url.Contains("/auth/login"));
				if (loginFrame != null)
				{
					return loginFrame;
				}

				if (await page.Locator("dma-home").Or(page.Locator("dma-app-ui")).First.IsVisibleAsync())
				{
					return null;
				}

				await page.WaitForTimeoutAsync(200);
			}
			while (DateTime.UtcNow < deadline);

			return page.MainFrame;
		}

		public static async Task DaasLoginAsync(IFrame frame, Credentials credentials)
		{
			if (frame is null)
			{
				throw new ArgumentNullException(nameof(frame));
			}

			if (credentials is null)
			{
				throw new ArgumentNullException(nameof(credentials));
			}

			var emailSignIn = frame.GetByText("Sign in with email");
			var anyLoginState = emailSignIn
				.Or(frame.Locator("dma-login-screen"))
				.Or(frame.Locator("dma-login"));

			try
			{
				await anyLoginState.First.WaitForAsync(new() { State = WaitForSelectorState.Visible });
			}
			catch (TimeoutException)
			{
				return;
			}

			if (!await emailSignIn.IsVisibleAsync())
				return;

			if(credentials.Email != null)
			{
				await frame.GetByPlaceholder("Email Address").FillAsync(credentials.Email);
			}
			else
			{
				throw new ArgumentNullException(nameof(credentials.Email), "Email must be provided for DAAS login.");
			}

			if (credentials.Password != null)
			{
				await frame.GetByPlaceholder("Password").FillAsync(credentials.Password);
			}
			else
			{
				throw new ArgumentNullException(nameof(credentials.Password), "Password must be provided for DAAS login.");
			}

			await frame.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
		}

		public static async Task LocalLoginAsync(IFrame frame, Credentials credentials)
		{
			if (frame is null)
			{
				throw new ArgumentNullException(nameof(frame));
			}

			if (credentials is null)
			{
				throw new ArgumentNullException(nameof(credentials));
			}

			var loginScreen = frame.Locator("dma-login-screen");
			var loginLocator = frame.Locator("dma-login");
			var anyLoginState = loginScreen.Or(loginLocator);

			try
			{
				await anyLoginState.First.WaitForAsync(new() { State = WaitForSelectorState.Visible });
			}
			catch (TimeoutException)
			{
				return;
			}

			if (!await loginScreen.IsVisibleAsync() && !await loginLocator.IsVisibleAsync())
				return;

			var userNameTextBox = frame.GetByRole(AriaRole.Textbox, new() { Name = "Username" });
			await userNameTextBox.WaitForAsync(new() { State = WaitForSelectorState.Visible });
			if (credentials.Username != null)
			{
				await userNameTextBox.FillAsync(credentials.Username);
			}
			else
			{
				throw new ArgumentNullException(nameof(credentials.Username), "Username must be provided for local login.");
			}

			if (credentials.Password != null)
			{
				await frame.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(credentials.Password);
			}
			else
			{
				throw new ArgumentNullException(nameof(credentials.Password), "Password must be provided for local login.");
			}

			var keepMeLoggedIn = frame.Locator("dma-switch").Filter(new() { HasTextString = "Keep me logged in" });

			if (await keepMeLoggedIn.IsVisibleAsync())
			{
				var hasCheckedClass = (await keepMeLoggedIn.GetAttributeAsync("class"))?.Contains("checked") == true;

				if (!hasCheckedClass)
				{
					await keepMeLoggedIn.Locator(".switch").ClickAsync();
				}
			}

			var logonButton = frame.GetByRole(AriaRole.Button, new() { Name = "Sign in"});
			await logonButton.ClickAsync();
		}

		public class Credentials
		{
			public Credentials(string? username, string? password, string? email)
			{
				if (!Keys.TryRetrieveKey("QAOpsDataMinerUser", out var userName) || string.IsNullOrWhiteSpace(userName))
					throw new InvalidOperationException("Could not retrieve QAOpsDataMinerUser.");

				if (!Keys.TryRetrieveKey("QAOpsDataMinerPassword", out var pws) || string.IsNullOrWhiteSpace(pws))
					throw new InvalidOperationException("Could not retrieve QAOpsDataMinerPassword.");

				if (username != null)
				{
					Username = username;
				}
				else
				{
					Username =userName;
				}

				if (password != null)
				{
					Password = password;
				}
				else
				{
					Password = pws;
				}

				if (email != null)
				{
					Email = email;
				}
				else
				{
					Email = "domain.create.data-analytics@skyline.be";
				}
			}

			public string? Username { get; }

			public string? Password { get; }

			public string? Email { get; }
		}
	}
}
