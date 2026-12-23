using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SafiStore.Api.Application.DTOs;
using SafiStore.Api.Infrastructure.Services;
using SafiStore.Api.Models.Auth;
using SafiStore.Api.Models.Domain;
using UserDto = SafiStore.Api.Models.Auth.UserDto;

namespace SafiStore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/auth")]
    [EnableRateLimiting("auth")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IJwtService _jwtService;
        private readonly IConfiguration _config;
        private readonly ILogger<AuthController> _logger;

        public AuthController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IJwtService jwtService,
            IConfiguration config,
            ILogger<AuthController> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _jwtService = jwtService;
            _config = config;
            _logger = logger;
        }

        private int AccessTokenMinutes =>
            int.TryParse(_config["JwtSettings:AccessTokenExpiryMinutes"], out var m) && m > 0 ? m : 60;

        private int RefreshTokenDays =>
            int.TryParse(_config["JwtSettings:RefreshTokenExpiryDays"], out var d) && d > 0 ? d : 7;

        private async Task<List<string>> ResolveRolesAsync(ApplicationUser user)
        {
            var roles = (await _userManager.GetRolesAsync(user)).ToList();
            if (roles.Count == 0 && !string.IsNullOrWhiteSpace(user.Role))
                roles.Add(user.Role);
            if (roles.Count == 0)
                roles.Add("Customer");
            return roles;
        }

        private static AuthResponse ValidationFailure(ModelStateDictionary modelState) => new()
        {
            Success = false,
            Message = "Validation failed",
            Errors = modelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList()
        };

        private AuthResponse BuildAuthResponse(ApplicationUser user, IList<string> roles, string accessToken, string refreshToken)
        {
            return new AuthResponse
            {
                Success = true,
                Message = "Authentication successful",
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                AccessTokenExpiry = DateTime.UtcNow.AddMinutes(AccessTokenMinutes),
                User = new UserDto
                {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email!,
                    Roles = roles,
                    CreatedAt = user.CreatedAt
                }
            };
        }

        // POST api/v1/auth/register
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            try
            {
                var existingUser = await _userManager.FindByEmailAsync(request.Email);
                if (existingUser != null)
                    return Conflict(new AuthResponse
                    {
                        Success = false,
                        Message = "Email already registered",
                        Errors = new List<string> { "Email is already in use" }
                    });

                var user = new ApplicationUser
                {
                    UserName = request.Email,
                    Email = request.Email,
                    FirstName = request.FirstName.Trim(),
                    LastName = request.LastName.Trim(),
                    Role = "Customer",
                    CreatedAt = DateTime.UtcNow,
                    EmailConfirmed = true,
                    IsActive = true
                };

                var result = await _userManager.CreateAsync(user, request.Password);
                if (!result.Succeeded)
                    return BadRequest(new AuthResponse
                    {
                        Success = false,
                        Message = "Registration failed",
                        Errors = result.Errors.Select(e => e.Description).ToList()
                    });

                var roleResult = await _userManager.AddToRoleAsync(user, "Customer");
                if (!roleResult.Succeeded)
                    _logger.LogWarning("Failed to add user {UserId} to Customer role", user.Id);

                var roles = await ResolveRolesAsync(user);
                var accessToken = _jwtService.GenerateAccessToken(user, roles);
                var refreshToken = _jwtService.GenerateRefreshToken();

                user.RefreshToken = refreshToken;
                user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(RefreshTokenDays);
                await _userManager.UpdateAsync(user);

                var response = BuildAuthResponse(user, roles, accessToken, refreshToken);
                response.Message = "Registration successful";
                return Ok(response);
            }
            catch (DbUpdateException dbEx)
            {
                _logger.LogError(dbEx, "Database error while registering user");
                return StatusCode(500, new AuthResponse
                {
                    Success = false,
                    Message = "Database error during registration. Please try again later."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during registration");
                return StatusCode(500, new AuthResponse
                {
                    Success = false,
                    Message = "An internal server error occurred during registration."
                });
            }
        }

        // POST api/v1/auth/login
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            var user = await _userManager.FindByEmailAsync(request.Email);
            if (user == null)
                return Unauthorized(new AuthResponse { Success = false, Message = "Invalid email or password" });

            if (!user.IsActive)
                return Unauthorized(new AuthResponse { Success = false, Message = "Account is disabled. Contact support." });

            var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
                return StatusCode(423, new AuthResponse { Success = false, Message = "Account locked. Try again after 5 minutes." });
            if (!result.Succeeded)
                return Unauthorized(new AuthResponse { Success = false, Message = "Invalid email or password" });

            var roles = await ResolveRolesAsync(user);
            var accessToken = _jwtService.GenerateAccessToken(user, roles);
            var refreshToken = _jwtService.GenerateRefreshToken();

            user.RefreshToken = refreshToken;
            user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(RefreshTokenDays);
            await _userManager.UpdateAsync(user);

            var response = BuildAuthResponse(user, roles, accessToken, refreshToken);
            response.Message = "Login successful";
            return Ok(response);
        }

        // POST api/v1/auth/refresh (refresh-token rotation)
        [HttpPost("refresh")]
        public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            System.Security.Claims.ClaimsPrincipal? principal;
            try
            {
                principal = _jwtService.GetPrincipalFromExpiredToken(request.AccessToken);
            }
            catch
            {
                principal = null;
            }

            if (principal == null)
                return Unauthorized(new AuthResponse { Success = false, Message = "Invalid access token" });

            var userIdStr = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                            ?? principal.FindFirst("id")?.Value;
            if (!int.TryParse(userIdStr, out var userId))
                return Unauthorized(new AuthResponse { Success = false, Message = "Invalid access token" });

            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null || !user.IsActive ||
                string.IsNullOrEmpty(user.RefreshToken) ||
                !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(user.RefreshToken),
                    System.Text.Encoding.UTF8.GetBytes(request.RefreshToken)) ||
                user.RefreshTokenExpiry <= DateTime.UtcNow)
            {
                return Unauthorized(new AuthResponse { Success = false, Message = "Invalid or expired refresh token" });
            }

            var roles = await ResolveRolesAsync(user);
            var newAccessToken = _jwtService.GenerateAccessToken(user, roles);
            var newRefreshToken = _jwtService.GenerateRefreshToken();

            user.RefreshToken = newRefreshToken;
            user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(RefreshTokenDays);
            await _userManager.UpdateAsync(user);

            return Ok(new AuthResponse
            {
                Success = true,
                Message = "Token refreshed",
                AccessToken = newAccessToken,
                RefreshToken = newRefreshToken,
                AccessTokenExpiry = DateTime.UtcNow.AddMinutes(AccessTokenMinutes)
            });
        }

        // POST api/v1/auth/logout
        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> Logout()
        {
            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var user = int.TryParse(userIdStr, out var id) ? await _userManager.FindByIdAsync(id.ToString()) : null;
            if (user != null)
            {
                user.RefreshToken = null;
                user.RefreshTokenExpiry = null;
                await _userManager.UpdateAsync(user);
            }
            return Ok(new AuthResponse { Success = true, Message = "Logged out successfully" });
        }

        // GET api/v1/auth/me
        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> GetCurrentUser()
        {
            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var user = int.TryParse(userIdStr, out var id) ? await _userManager.FindByIdAsync(id.ToString()) : null;
            if (user == null) return NotFound();

            var roles = await ResolveRolesAsync(user);
            return Ok(new UserDto
            {
                Id = user.Id,
                FirstName = user.FirstName,
                LastName = user.LastName,
                Email = user.Email!,
                Roles = roles,
                CreatedAt = user.CreatedAt
            });
        }

        // POST api/v1/auth/forgot-password
        [HttpPost("forgot-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            var user = await _userManager.FindByEmailAsync(request.Email);

            if (user != null)
            {
                // Generate the token in-process for a future email provider, but never log or
                // return it: logs and API responses are not a secure delivery channel.
                await _userManager.GeneratePasswordResetTokenAsync(user);
                _logger.LogInformation("Password reset requested for a registered account.");
            }

            // Same response whether or not the email exists (prevents account enumeration).
            return Ok(new AuthResponse
            {
                Success = true,
                Message = "If the email exists, a password reset link has been sent."
            });
        }

        // POST api/v1/auth/reset-password
        [HttpPost("reset-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            var user = await _userManager.FindByEmailAsync(request.Email);
            if (user == null)
                return BadRequest(new AuthResponse { Success = false, Message = "Invalid reset token or email." });

            var result = await _userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
            if (!result.Succeeded)
                return BadRequest(new AuthResponse
                {
                    Success = false,
                    Message = "Password reset failed.",
                    Errors = result.Errors.Select(e => e.Description).ToList()
                });

            // Revoke outstanding refresh tokens after a password reset.
            user.RefreshToken = null;
            user.RefreshTokenExpiry = null;
            await _userManager.UpdateAsync(user);

            return Ok(new AuthResponse
            {
                Success = true,
                Message = "Password has been reset successfully. Please login with your new password."
            });
        }

        // POST api/v1/auth/change-password
        [HttpPost("change-password")]
        [Authorize]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var user = int.TryParse(userIdStr, out var id) ? await _userManager.FindByIdAsync(id.ToString()) : null;
            if (user == null)
                return NotFound(new AuthResponse { Success = false, Message = "User not found." });

            var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
                return BadRequest(new AuthResponse
                {
                    Success = false,
                    Message = "Password change failed.",
                    Errors = result.Errors.Select(e => e.Description).ToList()
                });

            // Rotate refresh token so other sessions cannot continue silently.
            user.RefreshToken = null;
            user.RefreshTokenExpiry = null;
            await _userManager.UpdateAsync(user);

            return Ok(new AuthResponse { Success = true, Message = "Password changed successfully." });
        }

        // PUT api/v1/auth/profile
        [HttpPut("profile")]
        [Authorize]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileDto request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ValidationFailure(ModelState));

            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var user = int.TryParse(userIdStr, out var id) ? await _userManager.FindByIdAsync(id.ToString()) : null;
            if (user == null)
                return NotFound(new AuthResponse { Success = false, Message = "User not found." });

            if (!string.IsNullOrWhiteSpace(request.FirstName)) user.FirstName = request.FirstName.Trim();
            if (!string.IsNullOrWhiteSpace(request.LastName)) user.LastName = request.LastName.Trim();
            if (request.Address != null) user.Address = request.Address.Trim();
            if (request.City != null) user.City = request.City.Trim();
            if (request.Country != null) user.Country = request.Country.Trim();
            if (request.PostalCode != null) user.PostalCode = request.PostalCode.Trim();
            user.UpdatedAt = DateTime.UtcNow;

            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded)
                return BadRequest(new AuthResponse
                {
                    Success = false,
                    Message = "Profile update failed.",
                    Errors = result.Errors.Select(e => e.Description).ToList()
                });

            var roles = await ResolveRolesAsync(user);
            return Ok(new AuthResponse
            {
                Success = true,
                Message = "Profile updated successfully.",
                User = new UserDto
                {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email!,
                    Roles = roles,
                    CreatedAt = user.CreatedAt
                }
            });
        }
    }
}
