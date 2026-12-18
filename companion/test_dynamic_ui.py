import unittest
from unittest.mock import patch, Mock
from app import App
from processes import list_games

class DynamicConnectionTests(unittest.TestCase):
    def test_close_leaves_in_game_menu_and_controls_running(self):
        window=Mock()
        App.close(window)
        window.destroy.assert_called_once_with()
        window.client.request.assert_not_called()

    def test_reopen_reuses_responsive_bridge_without_injecting(self):
        class Client:
            def request(self,op):return {'ok':True,'pid':123,'in_world':True}
        class Window:client=Client()
        with patch('app.subprocess.run') as run:
            response=App.attach_worker(Window(),123)
        self.assertTrue(response['ok'])
        run.assert_not_called()

    def test_existing_other_game_is_not_replaced(self):
        class Client:
            def request(self,op):return {'ok':True,'pid':456}
        class Window:client=Client()
        response=App.attach_worker(Window(),123)
        self.assertFalse(response['ok'])
        self.assertIn('456',response['error'])

    def test_process_picker_returns_only_supported_games(self):
        for game in list_games():
            self.assertIn(game['name'].lower(),{'terraria.exe','terrariacompanion.exe'})
            self.assertGreater(game['pid'],0)

if __name__=='__main__':unittest.main()
