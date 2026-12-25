"""Text that asks for a password or a sign-in code, and text that only talks about one."""

import pytest

from ticketflow_ai.credentials import asks_for_a_secret


@pytest.mark.parametrize(
    "text",
    [
        # A real draft by qwen3:1.7b, and a real step.
        "Could you please provide the VPN configuration details (server address, username, "
        "password) and the error log details?",
        "Ask the user to provide the VPN configuration details (e.g., server address, username, "
        "password) and the error log details.",
        "Please send us your password.",
        # Another real one: a ticket is no place to send a password either.
        "Once verified, we will send you a new password to regain access to the portal.",
        "Please confirm your current password so we can check the account.",
        "What is your password?",
        "We need your password to continue.",
        "Reply with the 6-digit code on your phone, please, and the verification code.",
        "Please share your MFA code.",
        "Could we have your one-time code?",
        "Ask for the user's PIN.",
        "Por favor, envíenos su contraseña.",
        "Indique su usuario y contraseña.",
        "¿Cuál es su clave?",
        "Necesitamos el código de verificación que recibió.",
        "Please send us the code that was texted to you.",
        "Could you please let us know the code from your authenticator app?",
        "Please type your password in your reply.",
        "Por favor responda con su contraseña.",
        "¿Podría indicarnos el código que recibió por SMS?",
        "The support staff should ask for the user's password to resolve the issue.",
        "Send an email asking for the user's password.",
        "Do not hesitate to send us your password.",
        "Do not share it with anyone else, but send us your password.",
    ],
)
def test_a_request_for_a_secret_is_found(text: str) -> None:
    assert asks_for_a_secret(text)


@pytest.mark.parametrize(
    "text",
    [
        "Please do not send your password.",
        "Never share your password with anyone.",
        "Please don't share your verification code.",
        "Please confirm whether you typed your password.",
        "Please confirm if you have reset your password.",
        "Please reset your password from the self-service portal.",
        "Please send us the email that asks for your password.",
        "Please provide a screenshot of the password page.",
        "Please tell us the error code.",
        "Please provide the printer's model. Your password is not needed.",
        "Thank you. If you typed your password, change it now.",
        "No comparta su contraseña.",
        "Never share or send your password to anyone.",
        "Do not send or share your password.",
        "No comparta ni envíe su contraseña.",
        "Please confirm you can sign in with your new password.",
        "Please tell us the error you see after entering your password.",
        "The user received a suspicious email asking for their password, and typed it.",
        "The email asked them to confirm their password.",
        "Please send us the error code you received.",
        "Enter your password on the sign-in page.",
        "Por favor, confirme si cambió su contraseña.",
        "Por favor, indique el modelo de la impresora.",
        "Indique el método de recuperación de contraseña que usó.",
        "Provide the password recovery method.",
        "Please don\u2019t send your password.",
    ],
)
def test_other_text_about_secrets_is_not(text: str) -> None:
    assert not asks_for_a_secret(text)
