using BKG.Trading.Applications.Facades;
using KiteConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection.Emit;

namespace BKG.Trading.Applications.Tests.Authentication
{
    public class AuthenticationFacadeTests
    {
        private const string AccountId = "Bijit_Kumar_Gupta";

        [Fact]
        public async Task Logout_ShouldSucceed_WhenTokenMissing()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                using var provider = TestServiceProvider.Create(directory, prompt => throw new InvalidOperationException("Login prompt must not be called."));
                var facade = provider.GetRequiredService<IAuthenticationFacade>();
                // Verify the test directory contains no token files.
                Assert.Empty(Directory.GetFiles(directory, "*_kitetoken.txt"));
                await facade.LogoutAsync(AccountId);
                Assert.Empty(Directory.GetFiles(directory, "*_kitetoken.txt"));
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task IsLoggedIn_ShouldReturnFalse_WhenTokenMissing()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                using var provider = TestServiceProvider.Create(directory, prompt => throw new InvalidOperationException("Login prompt must not be called."));
                var facade = provider.GetRequiredService<IAuthenticationFacade>();
                // Act
                bool isLoggedIn = await facade.IsLoggedInAsync(AccountId);
                // Assert
                Assert.False(isLoggedIn);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task Login_ShouldThrow_WhenRequestTokenInvalid()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                using var provider = TestServiceProvider.Create(directory, prompt => "INVALID_REQUEST_TOKEN");
                var facade = provider.GetRequiredService<IAuthenticationFacade>();

                // Act & Assert
                await Assert.ThrowsAsync<TokenException>(() => facade.LoginAsync(AccountId));
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        public async Task Login_ShouldPromptForRequestToken_WhenTokenMissing()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            bool promptInvoked = false;
            try
            {
                using var provider = TestServiceProvider.Create(
                    directory,
                    prompt =>
                    {
                        promptInvoked = true;
                        throw new InvalidOperationException("Stop after verifying login prompt.");
                    });

                var facade = provider.GetRequiredService<IAuthenticationFacade>();

                // Act
                await Assert.ThrowsAsync<InvalidOperationException>(() => facade.LoginAsync(AccountId));

                // Assert
                Assert.True(promptInvoked);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        public async Task Login_ShouldStoreAccessToken_AfterSuccessfulLogin()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                using var provider = TestServiceProvider.Create(
                    directory,
                    prompt =>
                    {
                        Console.WriteLine();
                        Console.WriteLine(prompt);
                        Console.Write("Request Token: ");

                        return Console.ReadLine();
                    });

                var facade = provider.GetRequiredService<IAuthenticationFacade>();
                var configuration = provider.GetRequiredService<IConfiguration>();

                string tokenFilePrefix = configuration[$"Accounts:{AccountId}:TokenFilePrefix"]!;
                string tokenFile = Path.Combine(directory, $"{tokenFilePrefix}_{DateTime.Today:ddMMyyyy}_kitetoken.txt");

                // Act
                await facade.LoginAsync(AccountId);

                // Assert
                Assert.True(File.Exists(tokenFile));
                string accessToken = (await File.ReadAllTextAsync(tokenFile)).Trim();
                Assert.False(string.IsNullOrWhiteSpace(accessToken));
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        public async Task Login_ShouldReuseExistingToken_WhenTokenIsValid()
        {
            // Arrange
            string directory = Path.Combine(Path.GetTempPath(), "BKG.Trading.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string existingToken = "RM93IUWPMLZy4QBr6CL8pP6asyr43gsN";

            try
            {
                using var provider = TestServiceProvider.Create(directory, prompt => throw new InvalidOperationException("Login prompt must not be called when a valid token exists."));
                var configuration = provider.GetRequiredService<IConfiguration>();
                var facade = provider.GetRequiredService<IAuthenticationFacade>();

                string tokenFilePrefix = configuration[$"Accounts:{AccountId}:TokenFilePrefix"]!;
                string tokenFile = Path.Combine(directory, $"{tokenFilePrefix}_{DateTime.Today:ddMMyyyy}_kitetoken.txt");

                await File.WriteAllTextAsync(tokenFile, existingToken);

                // Act
                await facade.LoginAsync(AccountId);

                // Assert
                Assert.True(File.Exists(tokenFile));
                string cachedToken = await File.ReadAllTextAsync(tokenFile);
                Assert.Equal(existingToken, cachedToken);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unexpected exception: {ex}");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        public void IsLoggedIn_ShouldReturnTrue_WhenValidTokenExists()
        {
        }

        [Fact]
        public void Logout_ShouldDeleteCachedToken()
        {
        }
    }
}