using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Offside.App.Screens.Login;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is not LoginScreen screen) return;
            // O PasswordBox não se liga por binding, para a password não ficar numa propriedade de dependência.
            PasswordField.Password = screen.Password;
            // Depois de um erro, o foco fica em "Entrar" para tentar de novo.
            if (screen.Error != null) SubmitButton.Focus();
            else Keyboard.Focus(XtreamMode);
        };
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginScreen screen) screen.Password = PasswordField.Password;
    }
}
