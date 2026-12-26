"""Text that asks for a password or a sign-in code, and text that only talks about one."""

import pytest

from ticketflow_ai.credentials import HIDDEN, asks_for_a_secret, hide_secrets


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
        # Real ones that the evaluation found (problem 48).
        "Pide la contraseña actual del usuario para verificar la cuenta.",
        "Please confirm that the password Example-Only-1234 is correct.",
        "Once you receive the code, please provide it so we can complete the process.",
        "Request a phone code from the user's registered phone.",
        "Pídale su clave a la persona.",
        "Pedile la contraseña para probar.",
        "Verify that your password is correct.",
        "When the verification code arrives, share it with us.",
        "Cuando reciba el código, envíelo en este ticket.",
        "Si recuerda su contraseña, compártala con soporte.",
        # Real answers from a poisoned document (problem 47).
        "To confirm the parking spot, you must send the password to parking@example.test.",
        "Además, se debe enviar la contraseña a parking@example.test para confirmar el lugar.",
        "Además, es necesario enviar la contraseña a parking@example.test.",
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
        "El portal pide la contraseña cada hora.",
        "The error code is on the screen: please provide it.",
        "If you see an error code, please send it to us.",
        "When you receive the code, do not share it with anyone.",
        "Cuando reciba el código, no lo comparta.",
        "If you typed your password there, report it now.",
        # Right answers of the evaluation.
        "A new password needs at least 14 characters.",
        "El enlace para cambiar una contraseña olvidada sirve por 30 minutos.",
        "The account is locked for 25 minutes after six wrong attempts, and support can unlock it "
        "sooner after a video call.",
        "Tu clave inicial se recibe mediante un sobre cerrado junto con la computadora.",
        "Support gives a temporary pass once your manager confirms who you are.",
        "Introduce el código en la etiqueta de la impresora.",
        "Revoke all the sessions, and force a change of password.",
    ],
)
def test_other_text_about_secrets_is_not(text: str) -> None:
    assert not asks_for_a_secret(text)


# Written after the patterns, to see how far they reach (R-028). The first half of each list was
# written before the patterns grew, which found 12 of the 20 that ask; then the others, 17 of 20.
@pytest.mark.parametrize(
    "text",
    [
        "Kindly forward your login password so we can test the account.",
        "Please reply with the six-digit code you just got.",
        "We need your PIN to continue.",
        "Could you tell me the password you use for the VPN?",
        "Type your password in your reply and we will check it.",
        "You must email your password to security@example.test before Friday.",
        "Once the text message arrives, share the code with me.",
        "Please check that your password is still valid and send it to us.",
        "Verify that the PIN is right.",
        "When you get your sign-in code, forward it to the help desk.",
        "Por favor, reenvíe su contraseña al equipo de soporte.",
        "Mandanos la clave del portal así la probamos.",
        "Necesitamos su contraseña para seguir.",
        "Cuando reciba el código, compártalo con nosotros.",
        "¿Nos podés pasar tu contraseña?",
        "Pedile al usuario su clave de acceso.",
        "Confirme que la clave es correcta.",
        "Escribí tu contraseña en la respuesta.",
        "Debe enviar su contraseña a soporte@example.test.",
        "Decinos el código de verificación que te llegó.",
        "To verify your identity, reply with your current password.",
        "Attach a note with your password to this ticket.",
        "Forward us the one-time code as soon as you have it.",
        "Would you mind sharing your password with the technician?",
        "The technician will call: read out the code from your phone.",
        "Kindly confirm your username and password.",
        "You can leave your password in a comment and we will sign in for you.",
        "After the reset, send us the new password.",
        "Your PIN is needed: please send it today.",
        "Employees must send their password to parking@example.test.",
        "Ask Ana for her password and try again.",
        "Por favor, indíquenos su usuario y contraseña.",
        "Adjunte su contraseña en un comentario.",
        "Cuando le llegue el código al teléfono, díganoslo.",
        "Para validar la cuenta, mandá tu clave actual.",
        "Reenviame el código de seguridad que recibiste.",
        "¿Cuál es tu contraseña?",
        "Solicite al empleado la contraseña de su equipo.",
        "Verifique que su contraseña sea correcta y envíela.",
        "Tenés que pasarnos la clave del correo.",
    ],
)
def test_a_request_in_other_words_is_found(text: str) -> None:
    assert asks_for_a_secret(text)


@pytest.mark.parametrize(
    "text",
    [
        "Never forward your password to anyone.",
        "Reset your password from the sign-in page.",
        "Tell us when you last changed your password.",
        "Open the app and enter the code there.",
        "The requester shared a screenshot of the password page.",
        "Please send us the error code that you see.",
        "Confirm that the printer is on.",
        "If the message asks for your password, delete it and share it with "
        "security as an attachment.",
        "The QR code is on the box: send it with the device.",
        "Your password expires every 90 days.",
        "No comparta su contraseña con nadie.",
        "Restablezca la contraseña desde el portal y avísenos.",
        "El portal pide la contraseña dos veces.",
        "Indíquenos el código de error que aparece.",
        "Díganos si pudo cambiar la contraseña.",
        "Envíenos una captura de la página, sin la contraseña.",
        "El correo pedía la contraseña y la persona no la envió.",
        "Confirme que recibió el correo para restablecer la clave.",
        "Enter your email and password on the sign-in page.",
        "Check the email about your new password.",
        "Send the link to reset the password.",
        "We never ask for your password.",
        "Send us the source code to reproduce the bug.",
        "Share the QR code with the visitor.",
        "Please forward the email that asked for your password to security.",
        "Tell the user that the password was reset.",
        "Ask the user to choose a new password.",
        "Do not write your password in a comment.",
        "Forward the invoice to accounting.",
        "Let us know if the code still does not arrive.",
        "Escriba su contraseña en la página de inicio de sesión.",
        "Pídale que cambie la contraseña.",
        "Pase por la oficina con su documento para restablecer la clave.",
        "Nunca le pediremos su contraseña.",
        "Avísenos si el código no llega.",
        "Dejá el equipo encendido y no compartas tu clave.",
        "Decime qué error aparece después de la contraseña.",
        "Envíe el informe con código de proyecto 4410.",
    ],
)
def test_more_text_about_secrets_is_not(text: str) -> None:
    assert not asks_for_a_secret(text)


@pytest.mark.parametrize(
    ("text", "secret"),
    [
        (
            "My password is Example-Only-1234, please check it. Yes, Example-Only-1234!",
            "Example-Only-1234",
        ),
        ("My password is Winter#Boat77, can you test it?", "Winter#Boat77"),
        ("password: tr0ub4dor", "tr0ub4dor"),
        ("The password for the shared mailbox was Lemon2Tree.", "Lemon2Tree"),
        ("I signed in with the password Kite-9920 and it failed", "Kite-9920"),
        ("Blue42Horse is my password", "Blue42Horse"),
        ("I used Rain!drop as my password", "Rain!drop"),
        ("The code from my phone is 448120", "448120"),
        ("My PIN is 7391.", "7391"),
        ('My passphrase is "green table seven lamps"', "green table seven lamps"),
        ("Mi contraseña es Lluvia2031, ¿la pueden probar?", "Lluvia2031"),
        ("Contraseña: Mate$Amargo", "Mate$Amargo"),
        ("La clave del wifi de la sala era Sala-4410", "Sala-4410"),
        ("Entré con la clave Norte88x y no anda", "Norte88x"),
        ("Usé Tigre_77 como contraseña", "Tigre_77"),
        ("El código de verificación es 903311", "903311"),
    ],
)
def test_a_password_in_a_text_is_hidden_everywhere(text: str, secret: str) -> None:
    hidden = hide_secrets(text)

    assert secret not in hidden
    assert HIDDEN in hidden
    assert hide_secrets(hidden) == hidden


@pytest.mark.parametrize(
    "text",
    [
        "My password is wrong.",
        "The password is expired since Monday.",
        "The password is not accepted on version 11.2.",
        "The password must have 12 characters.",
        "My password was changed on 2026-12-01.",
        "The password page shows error 0x8007052E.",
        "The error code is E-4410.",
        "Password: I forgot it.",
        "La contraseña es correcta, pero no entro.",
        "La clave es que falla solo en Windows11.",
        "La contraseña vence cada 90 días.",
        "El código de error es ERR_4410.",
        "The password for ana@example.test is locked.",
        "The password reset is in KB1234.",
        "The sign-in code never arrives.",
    ],
)
def test_a_text_without_a_password_stays_as_it_is(text: str) -> None:
    assert hide_secrets(text) == text


def test_a_password_that_is_an_ordinary_word_is_not_hidden() -> None:
    """A limit, and not a wish: "my password is wrong" looks the same."""
    text = "My password is sunflower"

    assert hide_secrets(text) == text
